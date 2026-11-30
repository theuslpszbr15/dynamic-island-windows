package io.github.theuslpszbr15.dynamicisland

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** "Negar", "Parar de procurar" and the file offer's "Aceitar" / "Recusar" and a text's "Copiar" straight from the notifications.
 * Allowing a command always goes through the app and the screen lock; accepting a file needs the phone unlocked. */
class DenyReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.action) {
            ACTION_PAUSE -> return Link.pause(context)
            ACTION_STOP_RING -> { Ringer.stop(context); return }
            ACTION_ACCEPT_FILE -> return intent.getStringExtra(Notifications.EXTRA_FILE_ID)?.let { Link.acceptFile(context, it) } ?: Unit
            ACTION_COPY_FILE -> return intent.getStringExtra(Notifications.EXTRA_FILE_ID)?.let { Link.acceptFile(context, it, FileReceiver.Take.Copy) } ?: Unit
            ACTION_SAVE_FILE -> return intent.getStringExtra(Notifications.EXTRA_FILE_ID)?.let { Link.acceptFile(context, it, FileReceiver.Take.Save) } ?: Unit
            ACTION_DECLINE_FILE -> return intent.getStringExtra(Notifications.EXTRA_FILE_ID)?.let { Link.declineFile(context, it) } ?: Unit
            ACTION_COPY_TEXT -> return intent.getStringExtra(Notifications.EXTRA_FILE_ID)?.let { Link.copyText(context, it) } ?: Unit
        }
        val fingerprint = intent.getStringExtra(Notifications.EXTRA_FINGERPRINT) ?: return
        Link.decide(context, fingerprint, allow = false)
    }

    companion object {
        const val ACTION_PAUSE = "io.github.theuslpszbr15.dynamicisland.PAUSE"
        const val ACTION_STOP_RING = "io.github.theuslpszbr15.dynamicisland.STOP_RING"
        const val ACTION_ACCEPT_FILE = "io.github.theuslpszbr15.dynamicisland.ACCEPT_FILE"
        const val ACTION_DECLINE_FILE = "io.github.theuslpszbr15.dynamicisland.DECLINE_FILE"
        const val ACTION_COPY_FILE = "io.github.theuslpszbr15.dynamicisland.COPY_FILE"
        const val ACTION_SAVE_FILE = "io.github.theuslpszbr15.dynamicisland.SAVE_FILE"
        const val ACTION_COPY_TEXT = "io.github.theuslpszbr15.dynamicisland.COPY_TEXT"
    }
}
