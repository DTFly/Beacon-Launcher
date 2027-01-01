package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.catalog.CatalogException
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.time.Duration
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

internal class CatalogHttpClient(
    private val connectTimeout: Duration = Duration.ofSeconds(10),
    private val requestTimeout: Duration = Duration.ofSeconds(20),
) : AutoCloseable {
    private val executor: ExecutorService = Executors.newFixedThreadPool(4) { task ->
        Thread(task, "beacon-catalog-http-${THREAD_NUMBER.incrementAndGet()}").apply {
            isDaemon = true
        }
    }
    private val client = HttpClient.newBuilder()
        .version(HttpClient.Version.HTTP_1_1)
        .connectTimeout(connectTimeout)
        .followRedirects(HttpClient.Redirect.NORMAL)
        .executor(executor)
        .build()
    private val json = Json { ignoreUnknownKeys = true }

    suspend fun getObject(
        url: String,
        headers: Map<String, String> = emptyMap(),
    ): JsonObject = getJson(url, headers) as? JsonObject
        ?: throw CatalogException("目录接口返回的不是 JSON 对象")

    suspend fun getJson(
        url: String,
        headers: Map<String, String> = emptyMap(),
    ): JsonElement {
        val response = send(url, headers)
        if (response.statusCode() !in 200..299) {
            val host = runCatching { URI.create(url).host }.getOrDefault("下载源")
            throw CatalogException("$host 返回 HTTP ${response.statusCode()}")
        }
        return try {
            json.parseToJsonElement(response.body())
        } catch (cause: Exception) {
            throw CatalogException("目录接口响应格式无效", cause)
        }
    }

    private suspend fun send(
        url: String,
        headers: Map<String, String>,
    ): HttpResponse<String> = suspendCancellableCoroutine { continuation ->
        val builder = try {
            HttpRequest.newBuilder(URI.create(url))
                .timeout(requestTimeout)
                .header("Accept", "application/json")
                .header("User-Agent", USER_AGENT)
        } catch (cause: Exception) {
            continuation.resumeWithException(CatalogException("下载源地址无效", cause))
            return@suspendCancellableCoroutine
        }
        headers.forEach(builder::header)
        val future = client.sendAsync(builder.GET().build(), HttpResponse.BodyHandlers.ofString())
        continuation.invokeOnCancellation { future.cancel(true) }
        future.whenComplete { response, failure ->
            if (!continuation.isActive) return@whenComplete
            when {
                failure != null -> continuation.resumeWithException(
                    if (failure is java.util.concurrent.CancellationException) {
                        CancellationException("下载源请求已取消", failure)
                    } else {
                        CatalogException("无法连接下载源：${failure.message ?: "未知错误"}", failure)
                    },
                )
                else -> continuation.resume(response)
            }
        }
    }

    override fun close() {
        executor.shutdownNow()
    }

    private companion object {
        const val USER_AGENT = "BeaconLauncher/0.1.0 (+https://github.com/DTFly/Beacon-Launcher)"
        val THREAD_NUMBER = AtomicInteger()
    }
}
