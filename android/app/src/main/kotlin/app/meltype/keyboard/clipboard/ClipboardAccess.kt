// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.app.AppOpsManager
import android.content.Context
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.Process
import android.util.Log
import java.util.concurrent.Executors

internal enum class ClipboardAccessState {
    INITIALIZING,
    APP_DISABLED,
    OS_DENIED,
    ALLOWED,
}

internal fun resolveClipboardAccessState(
    appEnabled: Boolean?,
    osAllowed: Boolean,
    securityExceptionObserved: Boolean,
): ClipboardAccessState = when {
    appEnabled == null -> ClipboardAccessState.INITIALIZING
    !appEnabled -> ClipboardAccessState.APP_DISABLED
    !osAllowed || securityExceptionObserved -> ClipboardAccessState.OS_DENIED
    else -> ClipboardAccessState.ALLOWED
}

internal fun shouldLaunchPhotoPermissionDialog(hasFullImageAccess: Boolean): Boolean = !hasFullImageAccess

/** Android 9 以前は unsafeCheckOpNoThrow がない。照会できない端末では読み取り時の例外で判定する。 */
internal fun isClipboardAppOpAllowed(
    sdk: Int,
    legacyCheck: () -> Int,
    modernCheck: () -> Int,
    legacyNumericCheck: () -> Int = { throw NoSuchMethodException() },
): Boolean {
    val mode = try {
        if (sdk >= Build.VERSION_CODES.Q) modernCheck() else {
            try {
                legacyCheck()
            } catch (_: IllegalArgumentException) {
                // AOSP 8.x には READ_CLIPBOARD の数値コードしか公開されていない。
                legacyNumericCheck()
            }
        }
    } catch (_: SecurityException) {
        return true
    } catch (_: IllegalArgumentException) {
        return true
    } catch (_: ReflectiveOperationException) {
        return true
    } catch (_: LinkageError) {
        return true
    }
    // READ_CLIPBOARD は別の権限へのフォールバックがなく、ClipboardService は MODE_DEFAULT も拒否する。
    return mode != AppOpsManager.MODE_IGNORED && mode != AppOpsManager.MODE_ERRORED &&
        mode != AppOpsManager.MODE_DEFAULT
}

/** IME と設定画面で同じ許可状態と初回 DB 照会を使う。リスナーの登録・通知はメインスレッドで行う。 */
internal class ClipboardAccess private constructor(private val app: Context) {
    val core = CoreClipboardClient(app, ::nativeUnavailable)
    private val worker = Executors.newSingleThreadExecutor()
    // 許可解除を長いメディア読み取りやハッシュの後ろに並べない。
    private val settingsWorker = Executors.newSingleThreadExecutor()
    private val mainHandler = Handler(Looper.getMainLooper())
    private val listeners = mutableSetOf<() -> Unit>()
    private val appOps = app.getSystemService(AppOpsManager::class.java)
    private val clipboardNumericOp by lazy {
        val type = AppOpsManager::class.java
        val op = type.getField("OP_READ_CLIPBOARD").getInt(null)
        val check = type.getMethod("checkOpNoThrow", Int::class.javaPrimitiveType, Int::class.javaPrimitiveType, String::class.java)
        op to check
    }
    private var initializing = false
    @Volatile var permissionRevision = 0
        private set
    @Volatile private var state = ClipboardState()
    @Volatile private var revoking = false
    @Volatile private var unavailable = false
    val current: ClipboardState get() = state.let { if (revoking || unavailable) it.copy(enabled = false) else it }

    private fun nativeUnavailable() {
        unavailable = true
        mainHandler.post { notifyListeners() }
    }

    fun addListener(listener: () -> Unit) { listeners += listener }
    fun removeListener(listener: () -> Unit) { listeners -= listener }

    fun initialize() {
        if (unavailable || initializing || state.legacyMigrated) return
        initializing = true
        val revision = permissionRevision
        execute {
            val migrated = attempt { LegacyClipboardDbMigrator(app, core).migrate(core.state()) }
            mainHandler.post {
                initializing = false
                // DB の読取りと並行して切り替えた設定は、切り替え側の応答を優先する。
                if (migrated != null && revision == permissionRevision) publish(migrated)
            }
        }
    }

    fun execute(task: () -> Unit) { worker.execute { attempt(task) } }

    fun setEnabled(enabled: Boolean, onEnabled: () -> Unit = {}) {
        if (unavailable) return
        val revision = ++permissionRevision
        val now = System.currentTimeMillis()
        if (!enabled) {
            revoking = true
            notifyListeners()
        }
        settingsWorker.execute {
            val updated = attempt { core.setEnabled(enabled, now) }
            mainHandler.post {
                if (revision != permissionRevision) return@post
                // 保存に失敗したときも、解除を求められた履歴をこのセッションで再表示しない。
                if (updated != null) {
                    revoking = false
                    publish(updated)
                    if (enabled && updated.enabled == true) onEnabled()
                }
                initialize()
            }
        }
    }

    fun setRetention(days: Int) {
        val revision = permissionRevision
        execute {
            val updated = core.setRetention(days)
            mainHandler.post {
                if (revision == permissionRevision) publish(updated)
            }
        }
    }

    fun consumePill(clip: HistoryClip, token: String) {
        state = state.copy(consumedCopyToken = token)
        execute { core.consumePill(clip) }
    }

    private fun publish(updated: ClipboardState) {
        // 貼り付け直後に届いた別の応答で、消費済みピルの控えを巻き戻さない。
        val cached = state.consumedCopyToken
        state = if (cached == null) updated else updated.copy(consumedCopyToken = cached)
        notifyListeners()
    }

    private fun <T> attempt(action: () -> T): T? = try {
        action()
    } catch (error: Exception) {
        // クリップボード本文を診断ログに出さない。
        Log.w(TAG, "Clipboard history: " + error.javaClass.simpleName)
        null
    }

    private fun notifyListeners() { listeners.toList().forEach { it() } }

    fun watchOsPermission(listener: AppOpsManager.OnOpChangedListener) {
        try {
            appOps?.startWatchingMode(OPSTR_READ_CLIPBOARD, app.packageName, listener)
        } catch (_: SecurityException) {
        } catch (_: IllegalArgumentException) {
        }
    }

    fun stopWatchingOsPermission(listener: AppOpsManager.OnOpChangedListener) {
        appOps?.stopWatchingMode(listener)
    }

    fun isOsAccessAllowed(): Boolean {
        val manager = appOps ?: return true
        val uid = Process.myUid()
        val name = app.packageName
        @Suppress("DEPRECATION")
        return isClipboardAppOpAllowed(
            Build.VERSION.SDK_INT,
            legacyCheck = { manager.checkOpNoThrow(OPSTR_READ_CLIPBOARD, uid, name) },
            modernCheck = { manager.unsafeCheckOpNoThrow(OPSTR_READ_CLIPBOARD, uid, name) },
            legacyNumericCheck = {
                val (op, check) = clipboardNumericOp
                check.invoke(manager, op, uid, name) as Int
            },
        )
    }

    fun state(securityDenied: Boolean): ClipboardAccessState =
        resolveClipboardAccessState(current.enabled, isOsAccessAllowed(), securityDenied)

    companion object {
        private const val TAG = "ClipboardAccess"
        private const val OPSTR_READ_CLIPBOARD = "android:read_clipboard"
        @Volatile private var instance: ClipboardAccess? = null

        fun get(context: Context): ClipboardAccess = instance ?: synchronized(this) {
            instance ?: ClipboardAccess(context.applicationContext).also { instance = it }
        }
    }
}
