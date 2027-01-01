package dev.beacon.launcher.infrastructure.accounts

import java.io.IOException
import java.net.URI
import java.net.URLEncoder
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.nio.charset.StandardCharsets
import java.time.Duration
import java.util.concurrent.CompletionException
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException
import kotlinx.coroutines.suspendCancellableCoroutine

data class HttpResult(
    val status: Int,
    val body: String,
    val headers: Map<String, List<String>> = emptyMap(),
)

interface HttpTransport {
    suspend fun get(url: String, headers: Map<String, String> = emptyMap()): HttpResult

    suspend fun postJson(
        url: String,
        body: String,
        headers: Map<String, String> = emptyMap(),
    ): HttpResult

    suspend fun postForm(url: String, fields: Map<String, String>): HttpResult
}

class JdkHttpTransport : HttpTransport {
    private val clientLock = Any()

    @Volatile
    private var client: HttpClient? = null

    override suspend fun get(url: String, headers: Map<String, String>): HttpResult {
        val builder = HttpRequest.newBuilder(URI.create(url))
            .timeout(Duration.ofSeconds(30))
            .GET()
        headers.forEach(builder::header)
        return send(builder.build())
    }

    override suspend fun postJson(
        url: String,
        body: String,
        headers: Map<String, String>,
    ): HttpResult {
        val builder = HttpRequest.newBuilder(URI.create(url))
            .timeout(Duration.ofSeconds(30))
            .header("Content-Type", "application/json")
            .header("Accept", "application/json")
            .POST(HttpRequest.BodyPublishers.ofString(body))
        headers.forEach(builder::header)
        return send(builder.build())
    }

    override suspend fun postForm(url: String, fields: Map<String, String>): HttpResult {
        val body = fields.entries.joinToString("&") { (key, value) ->
            "${encode(key)}=${encode(value)}"
        }
        val request = HttpRequest.newBuilder(URI.create(url))
            .timeout(Duration.ofSeconds(30))
            .header("Content-Type", "application/x-www-form-urlencoded")
            .header("Accept", "application/json")
            .POST(HttpRequest.BodyPublishers.ofString(body))
            .build()
        return send(request)
    }

    private suspend fun send(request: HttpRequest): HttpResult = suspendCancellableCoroutine { continuation ->
        val activeClient = currentClient()
        val future = activeClient.sendAsync(
            request,
            HttpResponse.BodyHandlers.ofString(StandardCharsets.UTF_8),
        )
        continuation.invokeOnCancellation {
            future.cancel(true)
            resetClient(activeClient)
        }
        future.whenComplete { response, error ->
            if (!continuation.isActive) {
                resetClient(activeClient)
                return@whenComplete
            }
            if (error != null) {
                val cause = (error as? CompletionException)?.cause ?: error
                if (cause is IOException) resetClient(activeClient)
                continuation.resumeWithException(cause)
            } else {
                continuation.resume(
                    HttpResult(
                        status = response.statusCode(),
                        body = response.body(),
                        headers = response.headers().map(),
                    ),
                )
            }
        }
    }

    private fun resetClient(activeClient: HttpClient) {
        synchronized(clientLock) {
            if (client === activeClient) {
                client = null
            }
        }
    }

    private fun currentClient(): HttpClient = client ?: synchronized(clientLock) {
        client ?: createClient().also { client = it }
    }

    private fun createClient(): HttpClient = HttpClient.newBuilder()
        .connectTimeout(Duration.ofSeconds(15))
        .followRedirects(HttpClient.Redirect.NORMAL)
        .build()

    private fun encode(value: String): String = URLEncoder.encode(value, StandardCharsets.UTF_8)
}

