package dev.beacon.launcher.app.ui.navigation

internal enum class AppPage(
    val label: String,
    val icon: String,
) {
    MAIN("主页", "home.svg"),
    DOWNLOADS("下载", "download.svg"),
    MULTIPLAYER("联机", "multiplayer.svg"),
    SETTINGS("设置", "sliders.svg"),
    MORE("更多", "more.svg"),
}
