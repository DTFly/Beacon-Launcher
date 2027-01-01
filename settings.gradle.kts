pluginManagement {
    repositories {
        gradlePluginPortal()
        maven("https://maven.aliyun.com/repository/public")
        google()
        mavenCentral()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        maven("https://maven.aliyun.com/repository/public")
        google()
        mavenCentral()
    }
}

rootProject.name = "beacon-launcher"

include(
    ":app",
    ":library:common",
    ":core:model",
    ":core:domain",
    ":infrastructure:configuration",
    ":infrastructure:minecraft",
    ":infrastructure:accounts",
    ":infrastructure:download",
    ":infrastructure:launch",
    ":infrastructure:catalog",
)

