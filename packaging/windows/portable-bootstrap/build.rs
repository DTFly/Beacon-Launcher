use std::env;
use std::fs;
use std::path::PathBuf;

fn main() {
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
