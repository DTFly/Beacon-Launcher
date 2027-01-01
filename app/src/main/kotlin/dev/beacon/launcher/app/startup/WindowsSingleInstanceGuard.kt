package dev.beacon.launcher.app.startup

import com.sun.jna.Library
import com.sun.jna.Native
import com.sun.jna.Pointer
import com.sun.jna.WString
import dev.beacon.launcher.app.BeaconApplicationIdentity

internal class WindowsSingleInstanceGuard private constructor(
    private val handle: Pointer,
) : AutoCloseable {
    private var closed = false

    override fun close() {
        if (closed) return
        closed = true
        kernel32.CloseHandle(handle)
    }

    companion object {
        private const val ERROR_ALREADY_EXISTS = 183
        private const val SW_RESTORE = 9

        private interface Kernel32 : Library {
            fun CreateMutexW(
                attributes: Pointer?,
                initialOwner: Int,
                name: WString,
            ): Pointer?

            fun SetLastError(errorCode: Int)
            fun CloseHandle(handle: Pointer): Int
        }

        private interface User32 : Library {
            fun FindWindowW(className: WString?, windowName: WString?): Pointer?
            fun IsIconic(window: Pointer): Int
            fun ShowWindowAsync(window: Pointer, command: Int): Int
            fun SetForegroundWindow(window: Pointer): Int
        }

        private val kernel32 = Native.load("kernel32", Kernel32::class.java)
        private val user32 = Native.load("user32", User32::class.java)

        fun tryAcquire(
            name: String = BeaconApplicationIdentity.SINGLE_INSTANCE_MUTEX_NAME,
        ): WindowsSingleInstanceGuard? {
            kernel32.SetLastError(0)
            val handle = kernel32.CreateMutexW(null, 0, WString(name))
            val errorCode = Native.getLastError()
            if (handle == null) {
                throw IllegalStateException("Unable to create the launcher instance mutex ($errorCode)")
            }
            if (errorCode == ERROR_ALREADY_EXISTS) {
                kernel32.CloseHandle(handle)
                return null
            }
            if (errorCode != 0) {
                kernel32.CloseHandle(handle)
                throw IllegalStateException("Unable to acquire the launcher instance mutex ($errorCode)")
            }
            return WindowsSingleInstanceGuard(handle)
        }

        fun activateExistingWindow(
            title: String = BeaconApplicationIdentity.NAME,
        ): Boolean {
            val window = user32.FindWindowW(null, WString(title)) ?: return false
            if (user32.IsIconic(window) != 0) {
                user32.ShowWindowAsync(window, SW_RESTORE)
            }
            return user32.SetForegroundWindow(window) != 0
        }
    }
}
