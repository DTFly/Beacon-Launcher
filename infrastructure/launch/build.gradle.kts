plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.kotlin.serialization)
}

dependencies {
    implementation(project(":library:common"))
    implementation(project(":core:model"))
    implementation(project(":core:domain"))
    implementation(project(":infrastructure:download"))
    implementation(libs.kotlinx.coroutines.core)
    implementation(libs.kotlinx.serialization.json)
}
