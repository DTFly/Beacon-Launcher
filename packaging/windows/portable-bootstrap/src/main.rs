#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use sha2::{Digest, Sha256};
use std::collections::HashSet;
use std::env;
use std::ffi::{OsStr, OsString, c_void};
use std::fs;
use std::io::{self, Cursor};
#[cfg(windows)]
use std::os::windows::process::CommandExt;
use std::path::{Component, Path, PathBuf};
use std::process::{Command, id};
use std::time::{SystemTime, UNIX_EPOCH};
use zip::ZipArchive;

const PAYLOAD: &[u8] = include_bytes!(concat!(env!("OUT_DIR"), "/payload.zip"));
const DEPENDENCIES: &str = include_str!(concat!(env!("OUT_DIR"), "/dependencies.tsv"));
const CONFIG_FILE_NAME: &str = "beacon-launcher.json";
const COMPLETION_MARKER: &str = ".complete";
const DEPENDENCIES_READY_MARKER: &str = ".dependencies-ready";
const JAVA_RUNTIME_CACHE: &str = "java-runtime.txt";
const DEPENDENCY_BOOTSTRAP_MAIN: &str =
    "dev.beacon.launcher.infrastructure.download.bootstrap.DependencyBootstrapMainKt";
const APPLICATION_MAIN: &str = "dev.beacon.launcher.app.BeaconLauncherKt";
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Clone)]
struct JavaRuntime {
    javaw: PathBuf,
    java: PathBuf,
}

fn main() {
    if let Err(error) = run() {
        let message = format!(
            "Beacon Launcher 无法启动。\n\n{error}\n\n请检查 Java 17+、网络连接以及 .bl 目录的写入权限。"
        );
        show_error(&message);
    }
}

fn run() -> Result<(), Box<dyn std::error::Error>> {
    let build_id = build_id();
    let outer_directory = env::current_exe()?
        .parent()
        .ok_or("无法确定启动器所在目录")?
        .to_path_buf();
    let bl_root = prepare_bl_root(&outer_directory)?;
    let config_directory = bl_root.join("config");
    let legacy_config_file = config_directory.join(CONFIG_FILE_NAME);
    migrate_legacy_config(&outer_directory, &legacy_config_file)?;
    migrate_bl_layout(&bl_root)?;
    let runtime_directory = bl_root.join("runtime").join(&build_id);
    let dependency_directory = bl_root.join("dependencies");

    let java = read_cached_java(&bl_root)
        .or_else(|| find_system_java(&outer_directory))
        .ok_or(
            "未找到 Java 17 或更高版本。请安装 Java 17+，设置 JAVA_HOME，或在 .minecraft/runtime 中安装官方 Java 运行时。",
        )?;
    write_java_cache(&bl_root, &java);
    ensure_extracted(&runtime_directory, &build_id)?;
    let manifest_file = runtime_directory.join("dependencies.tsv");
    if !dependencies_are_ready(&runtime_directory, &dependency_directory, &build_id) {
        run_dependency_bootstrap(
            &java,
            &outer_directory,
            &runtime_directory,
            &dependency_directory,
            &manifest_file,
        )?;
        fs::write(
            runtime_directory.join(DEPENDENCIES_READY_MARKER),
            &build_id,
        )?;
    }
    cleanup_obsolete_runtime(&bl_root, &build_id);
    launch_application(
        &java,
        &outer_directory,
        &runtime_directory,
        &dependency_directory,
        &config_directory,
        env::args_os().skip(1),
    )?;
    Ok(())
}

fn read_cached_java(bl_root: &Path) -> Option<JavaRuntime> {
    let path = fs::read_to_string(bl_root.join("runtime").join(JAVA_RUNTIME_CACHE)).ok()?;
    normalize_runtime(Path::new(path.trim()))
}

fn write_java_cache(bl_root: &Path, java: &JavaRuntime) {
    let path = bl_root.join("runtime").join(JAVA_RUNTIME_CACHE);
    let value = java.javaw.to_string_lossy();
    if fs::read_to_string(&path).ok().as_deref() != Some(value.as_ref()) {
        let _ = fs::write(path, value.as_bytes());
    }
}

fn dependencies_are_ready(
    dependency_directory: &Path,
    download_cache: &Path,
    build_id: &str,
) -> bool {
    if fs::read_to_string(dependency_directory.join(DEPENDENCIES_READY_MARKER))
        .ok()
        .as_deref()
        != Some(build_id)
    {
        return false;
    }
    DEPENDENCIES
        .lines()
        .filter(|line| !line.trim().is_empty() && !line.trim_start().starts_with('#'))
        .filter_map(|line| line.split('\t').nth(1))
        .all(|sha256| {
            fs::metadata(download_cache.join(format!("{sha256}.jar")))
                .is_ok_and(|metadata| metadata.is_file() && metadata.len() > 0)
        })
}

fn build_id() -> String {
    let mut digest = Sha256::new();
    digest.update(PAYLOAD);
    digest.update(DEPENDENCIES.as_bytes());
    hex_prefix(&digest.finalize(), 16)
}

fn find_system_java(outer_directory: &Path) -> Option<JavaRuntime> {
    let mut candidates = Vec::new();
    if let Some(executable) = env::var_os("BEACON_JAVA_EXE") {
        candidates.push(PathBuf::from(executable));
    }
    for variable in ["BEACON_JAVA_HOME", "JAVA_HOME"] {
        if let Some(home) = env::var_os(variable) {
            let home = PathBuf::from(home);
            candidates.push(home.join("bin").join("javaw.exe"));
            candidates.push(home.join("bin").join("java.exe"));
        }
    }

    let mut runtime_roots = vec![outer_directory.join(".minecraft").join("runtime")];
    if let Some(app_data) = env::var_os("APPDATA") {
        runtime_roots.push(PathBuf::from(app_data).join(".minecraft").join("runtime"));
    }
    for root in runtime_roots {
        collect_java_candidates(&root, 0, &mut candidates);
    }

    if let Some(path) = env::var_os("PATH") {
        for directory in env::split_paths(&path) {
            candidates.push(directory.join("javaw.exe"));
            candidates.push(directory.join("java.exe"));
        }
    }

    let mut install_roots = Vec::new();
    for variable in ["ProgramFiles", "ProgramFiles(x86)"] {
        if let Some(program_files) = env::var_os(variable) {
            let root = PathBuf::from(program_files);
            install_roots.extend([
                root.join("Java"),
                root.join("Eclipse Adoptium"),
                root.join("Microsoft"),
                root.join("BellSoft"),
                root.join("Zulu"),
            ]);
        }
    }
    for root in install_roots {
        collect_direct_child_java(&root, &mut candidates);
    }

    let mut seen = HashSet::new();
    for candidate in candidates {
        let Some(runtime) = normalize_runtime(&candidate) else {
            continue;
        };
        if !seen.insert(runtime.javaw.clone()) {
            continue;
        }
        if java_major_version(&runtime.java).is_some_and(|major| major >= 17) {
            return Some(runtime);
        }
    }
    None
}

fn normalize_runtime(candidate: &Path) -> Option<JavaRuntime> {
    if !candidate.is_file() {
        return None;
    }
    let file_name = candidate.file_name()?.to_string_lossy();
    let (java, javaw) = if file_name.eq_ignore_ascii_case("java.exe") {
        let sibling_javaw = candidate.with_file_name("javaw.exe");
        (
            candidate.to_path_buf(),
            if sibling_javaw.is_file() {
                sibling_javaw
            } else {
                candidate.to_path_buf()
            },
        )
    } else if file_name.eq_ignore_ascii_case("javaw.exe") {
        let sibling_java = candidate.with_file_name("java.exe");
        (
            if sibling_java.is_file() {
                sibling_java
            } else {
                candidate.to_path_buf()
            },
            candidate.to_path_buf(),
        )
    } else {
        return None;
    };
    Some(JavaRuntime { javaw, java })
}

fn collect_java_candidates(root: &Path, depth: usize, output: &mut Vec<PathBuf>) {
    if depth > 7 || !root.is_dir() {
        return;
    }
    let mut entries = match fs::read_dir(root) {
        Ok(entries) => entries.flatten().collect::<Vec<_>>(),
        Err(_) => return,
    };
    entries.sort_by_key(|entry| entry.file_name());
    for entry in entries {
        let path = entry.path();
        if path.is_dir() {
            collect_java_candidates(&path, depth + 1, output);
        } else if path
            .file_name()
            .and_then(|name| name.to_str())
            .is_some_and(|name| {
                name.eq_ignore_ascii_case("javaw.exe") || name.eq_ignore_ascii_case("java.exe")
            })
        {
            output.push(path);
        }
    }
}

fn collect_direct_child_java(root: &Path, output: &mut Vec<PathBuf>) {
    let entries = match fs::read_dir(root) {
        Ok(entries) => entries.flatten().collect::<Vec<_>>(),
        Err(_) => return,
    };
    for entry in entries {
        if entry.path().is_dir() {
            let bin = entry.path().join("bin");
            output.push(bin.join("javaw.exe"));
            output.push(bin.join("java.exe"));
        }
    }
}

fn java_major_version(java: &Path) -> Option<u32> {
    let mut command = Command::new(java);
    command.arg("-version");
    #[cfg(windows)]
    {
        command.creation_flags(CREATE_NO_WINDOW);
    }
    let output = command.output().ok()?;
    let text = format!(
        "{} {}",
        String::from_utf8_lossy(&output.stdout),
        String::from_utf8_lossy(&output.stderr)
    );
    let version = text.split("version \"").nth(1)?.split('"').next()?;
    let mut parts = version.split(['.', '_', '-']);
    let first = parts.next()?.parse::<u32>().ok()?;
    if first == 1 {
        parts.next()?.parse().ok()
    } else {
        Some(first)
    }
}

fn prepare_bl_root(outer_directory: &Path) -> Result<PathBuf, Box<dyn std::error::Error>> {
    let mut candidates = vec![outer_directory.join(".bl")];
    if let Some(app_data) = env::var_os("APPDATA") {
        candidates.push(PathBuf::from(app_data).join(".bl"));
    }

    let mut last_error = None;
    for candidate in candidates {
        match prepare_bl_directory(&candidate) {
            Ok(()) => {
                hide_directory_only(&candidate);
                return Ok(candidate);
            }
            Err(error) => last_error = Some(error),
        }
    }
    Err(format!(
        "无法创建 .bl 数据目录：{}",
        last_error
            .map(|error| error.to_string())
            .unwrap_or_else(|| "没有可写目录".to_string())
    )
    .into())
}

fn prepare_bl_directory(root: &Path) -> io::Result<()> {
    fs::create_dir_all(root)?;
    let nonce = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_nanos();
    let probe = root.join(format!(".write-test-{}-{nonce}", id()));
    fs::write(&probe, b"ok")?;
    fs::remove_file(probe)?;
    for directory in [
        "config",
        "config/instances",
        "runtime",
        "dependencies",
        "cache/avatars",
        "cache/natives",
        "logs",
    ] {
        fs::create_dir_all(root.join(directory))?;
    }
    Ok(())
}

fn hide_directory_only(directory: &Path) {
    let path = wide(&directory.to_string_lossy());
    unsafe {
        let attributes = GetFileAttributesW(path.as_ptr());
        if attributes != u32::MAX {
            SetFileAttributesW(path.as_ptr(), attributes | 0x2);
        }
    }
}

fn migrate_bl_layout(root: &Path) -> io::Result<()> {
    merge_directory(
        &root.join("cache").join("downloads"),
        &root.join("dependencies"),
    )?;
    merge_directory(&root.join("deps"), &root.join("runtime"))?;

    let old_java_cache = root.join("cache").join(JAVA_RUNTIME_CACHE);
    let new_java_cache = root.join("runtime").join(JAVA_RUNTIME_CACHE);
    if old_java_cache.is_file() && !new_java_cache.exists() {
        if fs::rename(&old_java_cache, &new_java_cache).is_err() {
            fs::copy(&old_java_cache, &new_java_cache)?;
            let _ = fs::remove_file(&old_java_cache);
        }
    }

    if let Ok(entries) = fs::read_dir(root.join("logs")) {
        for entry in entries.flatten() {
            let name = entry.file_name();
            let name = name.to_string_lossy();
            if name.starts_with("minecraft-") || name.starts_with("launch-failed-") {
                let _ = fs::remove_file(entry.path());
            }
        }
    }
    Ok(())
}

fn merge_directory(source: &Path, target: &Path) -> io::Result<()> {
    if !source.is_dir() {
        return Ok(());
    }
    fs::create_dir_all(target)?;
    for entry in fs::read_dir(source)? {
        let entry = entry?;
        let source_path = entry.path();
        let target_path = target.join(entry.file_name());
        if source_path.is_dir() {
            merge_directory(&source_path, &target_path)?;
        } else if !target_path.exists() {
            if fs::rename(&source_path, &target_path).is_err() {
                fs::copy(&source_path, &target_path)?;
                fs::remove_file(&source_path)?;
            }
        } else {
            fs::remove_file(&source_path)?;
        }
    }
    let _ = fs::remove_dir(source);
    Ok(())
}

fn migrate_legacy_config(
    outer_directory: &Path,
    config_file: &Path,
) -> Result<(), Box<dyn std::error::Error>> {
    let legacy = outer_directory.join(CONFIG_FILE_NAME);
    if !config_file.is_file() && legacy.is_file() {
        if let Some(parent) = config_file.parent() {
            fs::create_dir_all(parent)?;
        }
        fs::copy(&legacy, config_file)?;
        let _ = fs::remove_file(legacy);
    }
    Ok(())
}

fn ensure_extracted(destination: &Path, build_id: &str) -> Result<(), Box<dyn std::error::Error>> {
    if payload_is_complete(destination, build_id) {
        return Ok(());
    }
    if let Some(parent) = destination.parent() {
        fs::create_dir_all(parent)?;
    }

    let mutex_name = wide(&format!("Local\\BeaconLauncherRuntime_{build_id}"));
    let mutex = unsafe { CreateMutexW(std::ptr::null_mut(), 0, mutex_name.as_ptr()) };
    if mutex.is_null() {
        return Err(format!("创建运行时互斥量失败（{}）", io::Error::last_os_error()).into());
    }
    let _guard = MutexGuard(mutex);
    let wait_result = unsafe { WaitForSingleObject(mutex, 120_000) };
    if wait_result != 0 && wait_result != 0x80 {
        return Err("等待启动器运行时解压超时".into());
    }
    if payload_is_complete(destination, build_id) {
        return Ok(());
    }
    extract_payload(destination, build_id)
}

fn payload_is_complete(destination: &Path, build_id: &str) -> bool {
    if fs::read_to_string(destination.join(COMPLETION_MARKER))
        .ok()
        .as_deref()
        != Some(build_id)
    {
        return false;
    }
    let Ok(mut archive) = ZipArchive::new(Cursor::new(PAYLOAD)) else {
        return false;
    };
    for index in 0..archive.len() {
        let Ok(file) = archive.by_index(index) else {
            return false;
        };
        if file.is_dir() {
            continue;
        }
        let Some(relative) = file.enclosed_name() else {
            return false;
        };
        if !destination.join(relative).is_file() {
            return false;
        }
    }
    true
}

fn extract_payload(destination: &Path, build_id: &str) -> Result<(), Box<dyn std::error::Error>> {
    let nonce = SystemTime::now().duration_since(UNIX_EPOCH)?.as_nanos();
    let temporary = destination.with_file_name(format!(
        "{}.tmp-{}-{nonce}",
        destination
            .file_name()
            .ok_or("无法确定解压目录名")?
            .to_string_lossy(),
        id()
    ));
    if temporary.exists() {
        fs::remove_dir_all(&temporary)?;
    }
    fs::create_dir_all(&temporary)?;

    let extraction = (|| -> Result<(), Box<dyn std::error::Error>> {
        let mut archive = ZipArchive::new(Cursor::new(PAYLOAD))?;
        for index in 0..archive.len() {
            let mut file = archive.by_index(index)?;
            let entry_name = file
                .name()
                .map(|name| name.to_string())
                .unwrap_or_else(|_| "<invalid-name>".to_string());
            let relative = file
                .enclosed_name()
                .ok_or_else(|| format!("内嵌载荷包含不安全路径：{entry_name}"))?;
            if relative
                .components()
                .any(|part| !matches!(part, Component::Normal(_)))
            {
                return Err(format!("内嵌载荷包含不安全路径：{entry_name}").into());
            }
            let output_path = temporary.join(relative);
            if file.is_dir() {
                fs::create_dir_all(&output_path)?;
            } else {
                if let Some(parent) = output_path.parent() {
                    fs::create_dir_all(parent)?;
                }
                let mut output = fs::File::create(&output_path)?;
                io::copy(&mut file, &mut output)?;
            }
        }
        fs::write(temporary.join(COMPLETION_MARKER), build_id)?;
        if destination.exists() {
            fs::remove_dir_all(destination)?;
        }
        fs::rename(&temporary, destination)?;
        Ok(())
    })();

    if extraction.is_err() && temporary.exists() {
        let _ = fs::remove_dir_all(&temporary);
    }
    extraction
}

fn run_dependency_bootstrap(
    java: &JavaRuntime,
    outer_directory: &Path,
    runtime_directory: &Path,
    dependency_directory: &Path,
    manifest_file: &Path,
) -> Result<(), Box<dyn std::error::Error>> {
    let mut command = Command::new(&java.java);
    command.current_dir(outer_directory);
    command.arg("-Dfile.encoding=UTF-8");
    command.arg("-cp").arg(runtime_directory.join("*"));
    command.arg(DEPENDENCY_BOOTSTRAP_MAIN);
    command.arg(dependency_directory);
    command.arg(manifest_file);
    #[cfg(windows)]
    {
        command.creation_flags(CREATE_NO_WINDOW);
    }
    let output = command.output()?;
    if !output.status.success() {
        let stderr = String::from_utf8_lossy(&output.stderr).trim().to_string();
        let stdout = String::from_utf8_lossy(&output.stdout).trim().to_string();
        let detail = if !stderr.is_empty() { stderr } else { stdout };
        let detail: String = detail.chars().take(4_000).collect();
        return Err(format!("首次启动依赖下载失败。\n\n{detail}").into());
    }
    Ok(())
}

fn cleanup_obsolete_runtime(bl_root: &Path, current_build_id: &str) {
    let deps_root = bl_root.join("runtime");
    if let Ok(entries) = fs::read_dir(&deps_root) {
        for entry in entries.flatten() {
            if entry.file_name().to_string_lossy() == current_build_id {
                continue;
            }
            if entry.path().is_dir() {
                let _ = fs::remove_dir_all(entry.path());
            }
        }
    }

    let required_hashes = DEPENDENCIES
        .lines()
        .filter(|line| !line.trim().is_empty() && !line.trim_start().starts_with('#'))
        .filter_map(|line| line.split('\t').nth(1))
        .collect::<HashSet<_>>();
    let download_cache = bl_root.join("dependencies");
    if let Ok(entries) = fs::read_dir(download_cache) {
        for entry in entries.flatten() {
            let path = entry.path();
            if !path.is_file() {
                continue;
            }
            let file_name = entry.file_name();
            let file_name = file_name.to_string_lossy();
            let required = file_name
                .strip_suffix(".jar")
                .is_some_and(|hash| required_hashes.contains(hash));
            if !required {
                let _ = fs::remove_file(path);
            }
        }
    }
}

fn launch_application(
    java: &JavaRuntime,
    outer_directory: &Path,
    runtime_directory: &Path,
    dependency_directory: &Path,
    config_directory: &Path,
    arguments: impl Iterator<Item = OsString>,
) -> Result<(), Box<dyn std::error::Error>> {
    let mut command = Command::new(&java.javaw);
    command.current_dir(outer_directory);
    command.arg("-Xms48m");
    command.arg("-Xmx192m");
    command.arg("-XX:+UseSerialGC");
    command.arg("-XX:MaxMetaspaceSize=144m");
    command.arg("-XX:ReservedCodeCacheSize=32m");
    command.arg("-XX:TieredStopAtLevel=1");
    command.arg("-XX:ActiveProcessorCount=4");
    command.arg("-Dfile.encoding=UTF-8");
    command
        .arg("-cp")
        .arg(application_classpath(runtime_directory, dependency_directory));
    command.arg(APPLICATION_MAIN);
    command.arg("--config-dir").arg(config_directory);
    command.arg("--launcher-dir").arg(outer_directory);
    forward_arguments(&mut command, arguments);
    command.spawn()?;
    Ok(())
}

fn application_classpath(dependency_directory: &Path, download_cache: &Path) -> OsString {
    let mut classpath = OsString::new();
    classpath.push(dependency_directory.join("*").as_os_str());
    classpath.push(";");
    classpath.push(download_cache.join("*").as_os_str());
    classpath
}

fn forward_arguments(command: &mut Command, arguments: impl Iterator<Item = OsString>) {
    let mut skip_next = false;
    for argument in arguments {
        if skip_next {
            skip_next = false;
            continue;
        }
        if argument == OsStr::new("--config")
            || argument == OsStr::new("--config-dir")
            || argument == OsStr::new("--launcher-dir")
        {
            skip_next = true;
            continue;
        }
        if argument.to_string_lossy().starts_with("--config=")
            || argument.to_string_lossy().starts_with("--config-dir=")
            || argument.to_string_lossy().starts_with("--launcher-dir=")
        {
            continue;
        }
        command.arg(argument);
    }
}

fn hex_prefix(bytes: &[u8], length: usize) -> String {
    let mut output = String::with_capacity(length);
    for byte in bytes {
        for nibble in [byte >> 4, byte & 0x0f] {
            if output.len() == length {
                return output;
            }
            output.push(char::from_digit(nibble as u32, 16).unwrap());
        }
    }
    output
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn show_error(message: &str) {
    let text = wide(message);
    let caption = wide("Beacon Launcher");
    unsafe {
        MessageBoxW(
            std::ptr::null_mut(),
            text.as_ptr(),
            caption.as_ptr(),
            0x0000_0010,
        );
    }
}

type Handle = *mut c_void;

struct MutexGuard(Handle);

impl Drop for MutexGuard {
    fn drop(&mut self) {
        unsafe {
            ReleaseMutex(self.0);
            CloseHandle(self.0);
        }
    }
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn CreateMutexW(attributes: *mut c_void, initial_owner: i32, name: *const u16) -> Handle;
    fn WaitForSingleObject(handle: Handle, milliseconds: u32) -> u32;
    fn ReleaseMutex(handle: Handle) -> i32;
    fn CloseHandle(handle: Handle) -> i32;
    fn GetFileAttributesW(file_name: *const u16) -> u32;
    fn SetFileAttributesW(file_name: *const u16, attributes: u32) -> i32;
}

#[link(name = "user32")]
unsafe extern "system" {
    fn MessageBoxW(window: *mut c_void, text: *const u16, caption: *const u16, kind: u32) -> i32;
}
