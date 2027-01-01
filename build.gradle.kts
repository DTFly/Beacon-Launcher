import java.io.File
import java.util.Properties
import org.jetbrains.kotlin.gradle.dsl.KotlinJvmProjectExtension

plugins {
    alias(libs.plugins.kotlin.jvm) apply false
    alias(libs.plugins.kotlin.serialization) apply false
}

val localProperties = Properties().apply {
    val file = rootProject.file("local.properties")
    if (file.isFile) {
        file.inputStream().use(::load)
    }
}

val sharedTestRoot = providers.gradleProperty("beacon.testDirectory").orNull
    ?: providers.environmentVariable("BEACON_TEST_DIRECTORY").orNull
    ?: localProperties.getProperty("beacon.testDirectory")?.takeIf(String::isNotBlank)
    ?: layout.projectDirectory.dir(".test-data").asFile.absolutePath

subprojects {
    plugins.withId("org.jetbrains.kotlin.jvm") {
        extensions.configure<KotlinJvmProjectExtension> {
            jvmToolchain(17)
        }
        dependencies {
            add("testImplementation", libs.junit.jupiter)
            add("testRuntimeOnly", libs.junit.platform.launcher)
        }
    }
    tasks.withType<Test>().configureEach {
        useJUnitPlatform()
        val testTempDirectory = File(sharedTestRoot, "gradle-tmp")
        systemProperty("beacon.testDirectory", sharedTestRoot)
        systemProperty("java.io.tmpdir", testTempDirectory.absolutePath)
        doFirst { testTempDirectory.mkdirs() }
    }
}

