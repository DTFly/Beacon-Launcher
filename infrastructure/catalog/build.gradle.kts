plugins {
    alias(libs.plugins.kotlin.jvm)
}

dependencies {
    implementation(project(":library:common"))
    implementation(project(":core:model"))
    implementation(project(":core:domain"))
    implementation(project(":infrastructure:download"))
    implementation(project(":infrastructure:launch"))
    implementation(libs.kotlinx.coroutines.core)
    implementation(libs.kotlinx.serialization.json)
}

tasks.jar {
    archiveBaseName.set("beacon-catalog-infrastructure")
}
