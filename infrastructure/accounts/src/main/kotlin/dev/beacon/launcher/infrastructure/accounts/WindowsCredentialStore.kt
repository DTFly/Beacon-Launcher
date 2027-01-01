package dev.beacon.launcher.infrastructure.accounts

import com.sun.jna.Memory
import com.sun.jna.Native
import com.sun.jna.NativeLibrary
import com.sun.jna.Pointer
import com.sun.jna.Structure
import com.sun.jna.WString
import com.sun.jna.ptr.PointerByReference
import java.io.IOException

interface CredentialStore {
    suspend fun put(accountId: String, value: String)
    suspend fun get(accountId: String): String?
    suspend fun delete(accountId: String)
}

/** Stores account tokens as Generic Credentials in Windows Credential Manager. */
class WindowsCredentialStore(
    private val targetPrefix: String = "BeaconLauncher.Account",
) : CredentialStore {
    override suspend fun put(accountId: String, value: String) {
        val bytes = value.toByteArray(Charsets.UTF_8)
        if (bytes.size > MAX_CREDENTIAL_BLOB_BYTES) {
            throw IOException("账户凭据超过 Windows 凭据管理器容量限制")
        }
        val blob = Memory(bytes.size.toLong())
        blob.write(0, bytes, 0, bytes.size)
        val credentialMemory = Memory(128)
        val credential = NativeCredential(credentialMemory).apply {
            type = CRED_TYPE_GENERIC
            targetName = WString(credentialTarget(accountId))
            userName = WString("Beacon Launcher")
            credentialBlobSize = bytes.size
            credentialBlob = blob
            persist = CRED_PERSIST_LOCAL_MACHINE
            write()
        }
        val written = credWrite.invokeInt(arrayOf(credential.pointer, 0)) != 0
        if (!written) {
            throw IOException("写入 Windows 凭据管理器失败（${Native.getLastError()}）")
        }
    }

    override suspend fun get(accountId: String): String? {
        val result = PointerByReference()
        val read = credRead.invokeInt(
            arrayOf(WString(credentialTarget(accountId)), CRED_TYPE_GENERIC, 0, result),
        ) != 0
        if (!read) {
            if (Native.getLastError() == ERROR_NOT_FOUND) return null
            throw IOException("读取 Windows 凭据管理器失败（${Native.getLastError()}）")
        }
        val pointer = result.value ?: return null
        try {
            val credential = NativeCredential(pointer).apply { read() }
            val size = credential.credentialBlobSize
            if (size < 0 || size > MAX_CREDENTIAL_BLOB_BYTES || credential.credentialBlob == null) {
                throw IOException("Windows 凭据内容无效")
            }
            return credential.credentialBlob!!.getByteArray(0, size).toString(Charsets.UTF_8)
        } finally {
            credFree.invokeVoid(arrayOf(pointer))
        }
    }

    override suspend fun delete(accountId: String) {
        val deleted = credDelete.invokeInt(
            arrayOf(WString(credentialTarget(accountId)), CRED_TYPE_GENERIC, 0),
        ) != 0
        if (!deleted && Native.getLastError() != ERROR_NOT_FOUND) {
            throw IOException("删除 Windows 凭据失败（${Native.getLastError()}）")
        }
    }

    private fun credentialTarget(accountId: String): String = "$targetPrefix.$accountId"

    private companion object {
        const val CRED_TYPE_GENERIC = 1
        const val CRED_PERSIST_LOCAL_MACHINE = 2
        const val ERROR_NOT_FOUND = 1168
        const val MAX_CREDENTIAL_BLOB_BYTES = 5 * 512

        val advapi32 = NativeLibrary.getInstance("advapi32")
        val credWrite = advapi32.getFunction("CredWriteW")
        val credRead = advapi32.getFunction("CredReadW")
        val credDelete = advapi32.getFunction("CredDeleteW")
        val credFree = advapi32.getFunction("CredFree")
    }
}

@Structure.FieldOrder(
    "flags",
    "type",
    "targetName",
    "comment",
    "lastWrittenLow",
    "lastWrittenHigh",
    "credentialBlobSize",
    "credentialBlob",
    "persist",
    "attributeCount",
    "attributes",
    "targetAlias",
    "userName",
)
internal class NativeCredential(pointer: Pointer) : Structure(pointer) {

    @JvmField var flags: Int = 0
    @JvmField var type: Int = 0
    @JvmField var targetName: WString? = null
    @JvmField var comment: WString? = null
    @JvmField var lastWrittenLow: Int = 0
    @JvmField var lastWrittenHigh: Int = 0
    @JvmField var credentialBlobSize: Int = 0
    @JvmField var credentialBlob: Pointer? = null
    @JvmField var persist: Int = 0
    @JvmField var attributeCount: Int = 0
    @JvmField var attributes: Pointer? = null
    @JvmField var targetAlias: WString? = null
    @JvmField var userName: WString? = null
}

