use std::env;
use std::fs;
use std::path::PathBuf;
use std::process::Command;

fn main() {
    write_windows_version_resource();

    let payload = env::var("BEACON_PAYLOAD").unwrap_or_else(|_| {
        PathBuf::from(env::var("CARGO_MANIFEST_DIR").unwrap())
            .join("../../../app/build/portable/payload.zip")
            .to_string_lossy()
            .into_owned()
    });
    println!("cargo:rerun-if-env-changed=BEACON_PAYLOAD");
    println!("cargo:rerun-if-changed={payload}");

    let output = PathBuf::from(env::var("OUT_DIR").unwrap()).join("payload.zip");
    fs::copy(&payload, &output)
        .unwrap_or_else(|error| panic!("failed to copy portable payload {payload}: {error}"));

    let dependencies = env::var("BEACON_DEPENDENCIES").unwrap_or_else(|_| {
        PathBuf::from(env::var("CARGO_MANIFEST_DIR").unwrap())
            .join("../../../app/build/portable/dependencies.tsv")
            .to_string_lossy()
            .into_owned()
    });
    println!("cargo:rerun-if-env-changed=BEACON_DEPENDENCIES");
    println!("cargo:rerun-if-changed={dependencies}");
    fs::copy(
        &dependencies,
        PathBuf::from(env::var("OUT_DIR").unwrap()).join("dependencies.tsv"),
    )
    .unwrap_or_else(|error| panic!("failed to copy dependency manifest {dependencies}: {error}"));
}

fn write_windows_version_resource() {
    if env::var("CARGO_CFG_TARGET_OS").as_deref() != Ok("windows") {
        return;
    }
    if env::var("CARGO_CFG_TARGET_ENV").as_deref() != Ok("msvc") {
        panic!("Beacon Launcher Windows version resources require the MSVC target");
    }

    println!("cargo:rerun-if-changed=Cargo.toml");
    println!("cargo:rerun-if-env-changed=RC");
    println!("cargo:rerun-if-env-changed=WindowsSdkDir");
    println!("cargo:rerun-if-env-changed=WindowsSdkVerBinPath");

    let version = env::var("CARGO_PKG_VERSION").expect("Cargo did not provide the package version");
    let (major, minor, patch, build) = numeric_version(&version);
    let resource_source = format!(
        r#"#pragma code_page(65001)

1 VERSIONINFO
FILEVERSION {major},{minor},{patch},{build}
PRODUCTVERSION {major},{minor},{patch},{build}
FILEFLAGSMASK 0x3fL
FILEFLAGS 0x0L
FILEOS 0x40004L
FILETYPE 0x1L
FILESUBTYPE 0x0L
BEGIN
    BLOCK "StringFileInfo"
    BEGIN
        BLOCK "080404b0"
        BEGIN
            VALUE "FileDescription", "Beacon Launcher 启动器"
            VALUE "FileVersion", "{major}.{minor}.{patch}.{build}"
            VALUE "InternalName", "BeaconLauncher"
            VALUE "LegalCopyright", "Copyright © 2026-2027 Beacon Launcher Contributors"
            VALUE "OriginalFilename", "BeaconLauncher.exe"
            VALUE "ProductName", "Beacon Launcher"
            VALUE "ProductVersion", "{version}"
        END
    END
    BLOCK "VarFileInfo"
    BEGIN
        VALUE "Translation", 0x0804, 1200
    END
END
"#
    );

    let output_directory = PathBuf::from(env::var("OUT_DIR").unwrap());
    let resource_source_path = output_directory.join("windows-version.rc");
    let resource_path = output_directory.join("windows-version.res");
    fs::write(&resource_source_path, resource_source)
        .unwrap_or_else(|error| panic!("failed to write Windows version resource: {error}"));

    let resource_compiler = find_resource_compiler();
    let status = Command::new(&resource_compiler)
        .arg("/nologo")
        .arg("/c65001")
        .arg("/fo")
        .arg(&resource_path)
        .arg(&resource_source_path)
        .status()
        .unwrap_or_else(|error| {
            panic!(
                "failed to run Windows resource compiler {}: {error}",
                resource_compiler.display()
            )
        });
    if !status.success() {
        panic!(
            "Windows resource compiler {} exited with {status}",
            resource_compiler.display()
        );
    }

    println!("cargo:rustc-link-arg={}", resource_path.display());
}

fn numeric_version(version: &str) -> (u16, u16, u16, u16) {
    let core = version.split(['-', '+']).next().unwrap_or(version);
    let mut parts = core.split('.').map(|part| part.parse::<u16>().unwrap_or(0));
    (
        parts.next().unwrap_or(0),
        parts.next().unwrap_or(0),
        parts.next().unwrap_or(0),
        parts.next().unwrap_or(0),
    )
}

fn find_resource_compiler() -> PathBuf {
    if let Some(configured) = env::var_os("RC") {
        let configured = PathBuf::from(configured);
        if configured.is_file() {
            return configured;
        }
        panic!(
            "RC points to a Windows resource compiler that does not exist: {}",
            configured.display()
        );
    }

    if let Some(path) = env::var_os("PATH") {
        if let Some(compiler) = env::split_paths(&path)
            .map(|directory| directory.join("rc.exe"))
            .find(|candidate| candidate.is_file())
        {
            return compiler;
        }
    }

    let architecture = match env::var("TARGET").as_deref() {
        Ok("x86_64-pc-windows-msvc") => "x64",
        Ok("i686-pc-windows-msvc") => "x86",
        Ok("aarch64-pc-windows-msvc") => "arm64",
        target => panic!("unsupported Windows resource target: {target:?}"),
    };

    let mut roots = Vec::new();
    if let Some(path) = env::var_os("WindowsSdkVerBinPath") {
        let candidate = PathBuf::from(path).join("rc.exe");
        if candidate.is_file() {
            return candidate;
        }
    }
    for variable in ["WindowsSdkDir", "ProgramFiles(x86)", "ProgramFiles"] {
        if let Some(root) = env::var_os(variable) {
            let root = PathBuf::from(root);
            roots.push(if variable == "WindowsSdkDir" {
                root.join("bin")
            } else {
                root.join("Windows Kits").join("10").join("bin")
            });
        }
    }

    for root in roots {
        let Ok(entries) = fs::read_dir(&root) else {
            continue;
        };
        let mut versions = entries
            .filter_map(Result::ok)
            .map(|entry| entry.path())
            .filter(|path| path.is_dir())
            .collect::<Vec<_>>();
        versions.sort();
        versions.reverse();
        for version in versions {
            let candidate = version.join(architecture).join("rc.exe");
            if candidate.is_file() {
                return candidate;
            }
        }
    }

    panic!(
        "Windows SDK resource compiler rc.exe was not found; install the Windows SDK or set RC to its full path"
    );
}
