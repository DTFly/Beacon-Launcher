package dev.beacon.launcher.infrastructure.accounts

class MemoryCredentialStore : CredentialStore {
    val values = mutableMapOf<String, String>()

    override suspend fun put(accountId: String, value: String) {
        values[accountId] = value
    }

    override suspend fun get(accountId: String): String? = values[accountId]

    override suspend fun delete(accountId: String) {
        values.remove(accountId)
    }
}

class FakeHttpTransport(
    private val handler: (method: String, url: String, body: String) -> HttpResult,
) : HttpTransport {
    override suspend fun get(url: String, headers: Map<String, String>): HttpResult =
        handler("GET", url, "")

    override suspend fun postJson(
        url: String,
        body: String,
        headers: Map<String, String>,
    ): HttpResult = handler("POST_JSON", url, body)

    override suspend fun postForm(url: String, fields: Map<String, String>): HttpResult =
        handler("POST_FORM", url, fields.entries.joinToString("&") { "${it.key}=${it.value}" })
}

