package io.github.theuslpszbr15.dynamicisland

import android.Manifest
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioAttributes
import android.media.AudioManager
import android.media.MediaPlayer
import android.media.RingtoneManager
import android.os.Handler
import android.os.Looper
import android.os.VibrationEffect
import android.os.Vibrator
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat

/**
 * "Achar o celular" from the PC: the alarm sound at full alarm volume (it plays on silent too) and vibration, for
 * [MAX_MS] or until "Parar" on the notification or in the app. The alarm volume goes back to what it was.
 */
object Ringer {
    const val NOTIFICATION_ID = 9
    const val MAX_MS = 30_000L

    private val main = Handler(Looper.getMainLooper())
    private var player: MediaPlayer? = null
    private var savedVolume = -1
    private val timeout = Runnable { stopNow() }
    private var app: Context? = null

    val ringing get() = player != null

    fun ring(context: Context) = main.post { start(context.applicationContext) }

    fun stop(context: Context) = main.post {
        app = app ?: context.applicationContext
        stopNow()
    }

    private fun start(context: Context) {
        stopNow()
        app = context
        val audio = context.getSystemService(AudioManager::class.java)
        try {
            savedVolume = audio.getStreamVolume(AudioManager.STREAM_ALARM)
            audio.setStreamVolume(AudioManager.STREAM_ALARM, audio.getStreamMaxVolume(AudioManager.STREAM_ALARM), 0)
        } catch (_: Exception) { savedVolume = -1 }
        val sound = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_ALARM) ?: RingtoneManager.getDefaultUri(RingtoneManager.TYPE_RINGTONE)
        player = try {
            MediaPlayer().apply {
                setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ALARM)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build())
                setDataSource(context, sound)
                isLooping = true
                prepare()
                start()
            }
        } catch (_: Exception) { null }
        try {
            context.getSystemService(Vibrator::class.java)?.vibrate(VibrationEffect.createWaveform(longArrayOf(0, 600, 400), 0))
        } catch (_: Exception) {}
        notify(context)
        main.postDelayed(timeout, MAX_MS)
        Link.update { it.copy(ringing = true) }
    }

    private fun stopNow() {
        main.removeCallbacks(timeout)
        player?.let { try { it.stop() } catch (_: Exception) {}; it.release() }
        player = null
        val context = app ?: return
        try { context.getSystemService(Vibrator::class.java)?.cancel() } catch (_: Exception) {}
        if (savedVolume >= 0) {
            try { context.getSystemService(AudioManager::class.java).setStreamVolume(AudioManager.STREAM_ALARM, savedVolume, 0) } catch (_: Exception) {}
            savedVolume = -1
        }
        NotificationManagerCompat.from(context).cancel(NOTIFICATION_ID)
        Link.update { it.copy(ringing = false) }
    }

    private fun notify(context: Context) {
        if (ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return
        val stop = PendingIntent.getBroadcast(
            context, NOTIFICATION_ID, Intent(context, DenyReceiver::class.java).setAction(DenyReceiver.ACTION_STOP_RING),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val notification = NotificationCompat.Builder(context, Notifications.FIND_CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_bit)
            .setContentTitle("Achou!")
            .setContentText("O PC está procurando este celular. Toque em Parar.")
            .setPriority(NotificationCompat.PRIORITY_MAX)
            .setCategory(NotificationCompat.CATEGORY_ALARM)
            .setOngoing(true)
            .setSilent(true)
            .setContentIntent(stop)
            .setDeleteIntent(stop)
            .addAction(0, "Parar", stop)
            .build()
        NotificationManagerCompat.from(context).notify(NOTIFICATION_ID, notification)
    }
}
