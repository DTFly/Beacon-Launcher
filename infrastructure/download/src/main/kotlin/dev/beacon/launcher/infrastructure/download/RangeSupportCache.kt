package dev.beacon.launcher.infrastructure.download

import java.util.concurrent.ConcurrentHashMap

internal class RangeSupportCache {
    enum class State {
        SUPPORTED,
        UNSUPPORTED,
    }

    private val states = ConcurrentHashMap<String, State>()

    fun get(source: String): State? = states[EndpointHealthRegistry.originKey(source)]

    fun put(source: String, state: State) {
        states[EndpointHealthRegistry.originKey(source)] = state
    }
}
