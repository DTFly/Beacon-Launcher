import java.io.File
import java.security.MessageDigest
import java.util.Properties
import org.gradle.api.DefaultTask
import org.gradle.api.artifacts.Configuration
import org.gradle.api.artifacts.component.ModuleComponentIdentifier
import org.gradle.api.artifacts.component.ProjectComponentIdentifier
import org.gradle.api.file.ConfigurableFileCollection
import org.gradle.api.file.DirectoryProperty
import org.gradle.api.file.RegularFileProperty
import org.gradle.api.provider.ListProperty
import org.gradle.api.provider.Property
import org.gradle.api.provider.Provider
import org.gradle.api.tasks.Classpath
import org.gradle.api.tasks.Input
import org.gradle.api.tasks.InputFile
import org.gradle.api.tasks.OutputDirectory
import org.gradle.api.tasks.OutputFile
import org.gradle.api.tasks.TaskAction
import org.gradle.jvm.tasks.Jar

plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.compose.multiplatform)
}

val portableBootstrapRuntimeClasspath = configurations.create("portableBootstrapRuntimeClasspath") {
    isCanBeConsumed = false
    isCanBeResolved = true
}

dependencies {
    implementation(project(":library:common"))
    implementation(project(":core:model"))
    implementation(project(":core:domain"))
    implementation(project(":infrastructure:configuration"))
    implementation(project(":infrastructure:accounts"))
    implementation(project(":infrastructure:catalog"))
    implementation(project(":infrastructure:download"))
    implementation(project(":infrastructure:launch"))
    implementation(project(":infrastructure:minecraft"))

    implementation(libs.kotlinx.coroutines.core)
    implementation(libs.jna)
    implementation("org.jetbrains.compose.ui:ui-desktop:${libs.versions.compose.get()}")
    implementation("org.jetbrains.compose.foundation:foundation-desktop:${libs.versions.compose.get()}")
    implementation(
        "org.jetbrains.compose.material3:material3-desktop:${libs.versions.composeMaterial3.get()}",
    )
    implementation("org.jetbrains.skiko:skiko-awt-runtime-windows-x64:${libs.versions.skiko.get()}")

    add(portableBootstrapRuntimeClasspath.name, project(":infrastructure:download"))
    add(portableBootstrapRuntimeClasspath.name, "org.jetbrains:annotations:23.0.0")
}

configurations.configureEach {
    resolutionStrategy.dependencySubstitution {
        substitute(module("org.jetbrains.skiko:skiko-awt-runtime-all"))
            .using(module("org.jetbrains.skiko:skiko-awt-runtime-windows-x64:${libs.versions.skiko.get()}"))
            .because("Windows x64 only needs the Windows x64 Skiko runtime")
    }
}

compose.desktop {
    application {
        mainClass = "dev.beacon.launcher.app.BeaconLauncherKt"
    }
}

val localProperties = Properties().apply {
    val file = rootProject.file("local.properties")
    if (file.isFile) {
        file.inputStream().use(::load)
    }
}
val configuredMicrosoftClientId = providers.gradleProperty("beacon.microsoft.clientId")
    .orElse(providers.environmentVariable("BEACON_MICROSOFT_CLIENT_ID"))
    .orElse(localProperties.getProperty("beacon.microsoft.clientId", ""))
    .get()
val configuredCurseForgeApiKey = providers.gradleProperty("beacon.curseforge.apiKey")
    .orElse(providers.environmentVariable("BEACON_CURSEFORGE_API_KEY"))
    .orElse(localProperties.getProperty("beacon.curseforge.apiKey", ""))
    .get()
val generatedRuntimeConfigDirectory = layout.buildDirectory.dir(
    "generated/source/runtimeConfig/kotlin/dev/beacon/launcher/app/config",
)
abstract class GenerateRuntimeConfiguration : DefaultTask() {
    @get:Input
    abstract val microsoftClientId: Property<String>

    @get:Input
    abstract val curseForgeApiKey: Property<String>

    @get:OutputDirectory
    abstract val outputDirectory: DirectoryProperty

    @TaskAction
    fun generate() {
        val directory = outputDirectory.get().asFile
        directory.mkdirs()
        directory.resolve("MicrosoftClientConfiguration.kt").writeText(
            """
            package dev.beacon.launcher.app.config

            internal object MicrosoftClientConfiguration {
                const val CLIENT_ID: String = "${microsoftClientId.get().escapedForKotlin()}"
            }
            """.trimIndent() + "\n",
            Charsets.UTF_8,
        )
        directory.resolve("ContentProviderConfiguration.kt").writeText(
            """
            package dev.beacon.launcher.app.config

            internal object ContentProviderConfiguration {
                const val CURSEFORGE_API_KEY: String = "${curseForgeApiKey.get().escapedForKotlin()}"
            }
            """.trimIndent() + "\n",
            Charsets.UTF_8,
        )
    }

    private fun String.escapedForKotlin(): String = replace("\\", "\\\\")
        .replace("\"", "\\\"")
        .replace("$", "\\$")
}
val generateRuntimeConfiguration = tasks.register<GenerateRuntimeConfiguration>(
    "generateRuntimeConfiguration",
) {
    microsoftClientId.set(configuredMicrosoftClientId)
    curseForgeApiKey.set(configuredCurseForgeApiKey)
    outputDirectory.set(generatedRuntimeConfigDirectory)
}
kotlin.sourceSets.named("main") {
    kotlin.srcDir(generatedRuntimeConfigDirectory)
}
tasks.named("compileKotlin") {
    dependsOn(generateRuntimeConfiguration)
}

private fun Configuration.portableArtifactDescriptors(): Provider<List<String>> =
    incoming.artifactView { lenient(false) }.artifacts.resolvedArtifacts.map { artifacts ->
        artifacts.map { artifact ->
            val component = artifact.id.componentIdentifier
            when (component) {
                is ModuleComponentIdentifier -> {
                    val repository = if (
                        component.group.startsWith("androidx.") ||
                        component.group.startsWith("com.android.")
                    ) {
                        "google"
                    } else {
                        "central"
                    }
                    val mavenPath = listOf(
                        component.group.replace('.', '/'),
                        component.module,
                        component.version,
                        artifact.file.name,
                    ).joinToString("/")
                    listOf(
                        artifact.file.absolutePath,
                        "${component.group}:${component.module}:${component.version}",
                        mavenPath,
                        repository,
                    ).joinToString("\t")
                }

                is ProjectComponentIdentifier -> listOf(
                    artifact.file.absolutePath,
                    "project:${component.projectPath}",
                    "",
                    "central",
                ).joinToString("\t")

                else -> error("Unsupported portable artifact component: ${component.displayName}")
            }
        }.sorted()
    }

abstract class PreparePortableRuntime : DefaultTask() {
    private data class ArtifactDescriptor(
        val file: File,
        val componentKey: String,
        val mavenPath: String?,
        val repository: Repository,
    ) {
        val isProject: Boolean get() = mavenPath == null
    }

    private enum class Repository(val manifestId: String) {
        CENTRAL("central"),
        GOOGLE("google"),
    }

    @get:InputFile
    abstract val applicationJar: RegularFileProperty

    @get:Classpath
    abstract val applicationRuntimeFiles: ConfigurableFileCollection

    @get:Classpath
    abstract val bootstrapRuntimeFiles: ConfigurableFileCollection

    @get:Input
    abstract val applicationArtifacts: ListProperty<String>

    @get:Input
    abstract val bootstrapArtifacts: ListProperty<String>

    @get:OutputDirectory
    abstract val payloadDirectory: DirectoryProperty

    @get:OutputFile
    abstract val dependenciesManifest: RegularFileProperty

    @TaskAction
    fun prepare() {
        val application = applicationArtifacts.get().map(::parseArtifact)
        val bootstrap = bootstrapArtifacts.get().map(::parseArtifact)
        val embeddedByKey = linkedMapOf<String, ArtifactDescriptor>()

        fun embed(descriptor: ArtifactDescriptor) {
            val existing = embeddedByKey.putIfAbsent(descriptor.componentKey, descriptor)
            if (existing != null) {
                require(existing.file.canonicalFile == descriptor.file.canonicalFile) {
                    "Conflicting portable artifacts for ${descriptor.componentKey}"
                }
            }
        }

        bootstrap.forEach(::embed)
        application.filter(ArtifactDescriptor::isProject).forEach(::embed)

        val embeddedExternalKeys = embeddedByKey.values
            .filterNot(ArtifactDescriptor::isProject)
            .mapTo(mutableSetOf(), ArtifactDescriptor::componentKey)
        val downloadedDependencies = application
            .filterNot(ArtifactDescriptor::isProject)
            .filterNot { it.componentKey in embeddedExternalKeys }
            .sortedBy { it.componentKey }

        val payloadRoot = payloadDirectory.get().asFile
        payloadRoot.deleteRecursively()
        payloadRoot.mkdirs()
        val usedFileNames = mutableSetOf<String>()

        fun allocateFileName(preferred: String, qualifier: String): String {
            if (usedFileNames.add(preferred)) return preferred

            val extension = preferred.substringAfterLast('.', "")
            val stem = if (extension.isEmpty()) preferred else preferred.removeSuffix(".$extension")
            val safeQualifier = qualifier.replace(Regex("[^A-Za-z0-9._-]"), "-")
            val qualified = if (extension.isEmpty()) {
                "$stem--$safeQualifier"
            } else {
                "$stem--$safeQualifier.$extension"
            }
            if (usedFileNames.add(qualified)) return qualified

            var index = 2
            while (true) {
                val numbered = if (extension.isEmpty()) {
                    "$stem--$safeQualifier-$index"
                } else {
                    "$stem--$safeQualifier-$index.$extension"
                }
                if (usedFileNames.add(numbered)) return numbered
                index += 1
            }
        }

        val embeddedFiles = buildList {
            add(
                applicationJar.get().asFile to allocateFileName(
                    preferred = "app.jar",
                    qualifier = "beacon-launcher-app",
                ),
            )
            embeddedByKey.values
                .sortedBy { it.componentKey }
                .forEach { descriptor ->
                    val qualifier = descriptor.componentKey.substringBefore(':')
                    add(
                        descriptor.file to allocateFileName(
                            preferred = descriptor.file.name,
                            qualifier = qualifier,
                        ),
                    )
                }
        }

        for ((source, targetName) in embeddedFiles) {
            source.copyTo(payloadRoot.resolve(targetName), overwrite = true)
        }

        val manifestLines = downloadedDependencies.map { descriptor ->
            val localName = allocateFileName(
                preferred = descriptor.file.name,
                qualifier = descriptor.componentKey.substringBefore(':'),
            )
            listOf(
                localName,
                sha256(descriptor.file),
                requireNotNull(descriptor.mavenPath),
                descriptor.repository.manifestId,
            ).joinToString("\t")
        }.sorted()

        val manifest = dependenciesManifest.get().asFile
        manifest.parentFile.mkdirs()
        manifest.writeText(manifestLines.joinToString("\n", postfix = "\n"), Charsets.UTF_8)
    }

    private fun parseArtifact(line: String): ArtifactDescriptor {
        val fields = line.split('\t')
        require(fields.size == 4) { "Invalid portable artifact descriptor: $line" }
        return ArtifactDescriptor(
            file = File(fields[0]),
            componentKey = fields[1],
            mavenPath = fields[2].takeIf(String::isNotEmpty),
            repository = Repository.entries.first { it.manifestId == fields[3] },
        )
    }

    private fun sha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(64 * 1024)
            while (true) {
                val count = input.read(buffer)
                if (count < 0) break
                digest.update(buffer, 0, count)
            }
        }
        return digest.digest().joinToString("") { byte ->
            (byte.toInt() and 0xFF).toString(16).padStart(2, '0')
        }
    }
}

val preparePortableRuntime = tasks.register<PreparePortableRuntime>("preparePortableRuntime") {
    group = "distribution"
    description = "Prepares embedded application jars and the downloadable runtime dependency manifest."
    applicationJar.set(tasks.named<Jar>("jar").flatMap(Jar::getArchiveFile))
    applicationRuntimeFiles.from(configurations.named("runtimeClasspath"))
    bootstrapRuntimeFiles.from(portableBootstrapRuntimeClasspath)
    applicationArtifacts.set(
        configurations.named("runtimeClasspath").get().portableArtifactDescriptors(),
    )
    bootstrapArtifacts.set(portableBootstrapRuntimeClasspath.portableArtifactDescriptors())
    payloadDirectory.set(layout.buildDirectory.dir("portable/payload"))
    dependenciesManifest.set(layout.buildDirectory.file("portable/dependencies.tsv"))
}
