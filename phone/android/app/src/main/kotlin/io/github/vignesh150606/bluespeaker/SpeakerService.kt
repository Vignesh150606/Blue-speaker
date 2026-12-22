package io.github.vignesh150606.bluespeaker

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.PowerManager
import android.provider.Settings
import io.github.vignesh150606.bluespeaker.Speaker.Phase
import io.github.vignesh150606.bluespeaker.engine.Laptop
import io.github.vignesh150606.bluespeaker.engine.PhoneVolume
import io.github.vignesh150606.bluespeaker.engine.SpeakerClient
import io.github.vignesh150606.bluespeaker.engine.SpeakerListener
import io.github.vignesh150606.bluespeaker.engine.StopReason
import java.net.InetSocketAddress
import kotlin.concurrent.thread
import kotlin.math.roundToInt

/** Android counts volume in steps, often 15 of them. */
private class MediaVolume(private val audio: AudioManager) : PhoneVolume {
    private val steps = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
    override fun get() = (audio.getStreamVolume(AudioManager.STREAM_MUSIC) * 100f / steps).roundToInt()
    override fun set(percent: Int) = audio.setStreamVolume(AudioManager.STREAM_MUSIC, (percent * steps / 100f).roundToInt(), 0)
}

/** Keeps playing while the screen is off or another app is open. */
class SpeakerService : Service() {
    private lateinit var audio: AudioManager
    private lateinit var focus: AudioFocusRequest
    private lateinit var wakeLock: PowerManager.WakeLock
    private val wifiLocks = mutableListOf<WifiManager.WifiLock>()
    private lateinit var multicastLock: WifiManager.MulticastLock
    private var client: SpeakerClient? = null

    private val headphonesUnplugged = object : BroadcastReceiver() {
        // Don't suddenly play out loud what was private a moment ago.
        override fun onReceive(context: Context, intent: Intent) = hold(true)
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        audio = getSystemService(AudioManager::class.java)
        focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(AudioOutput.ATTRIBUTES)
            .setOnAudioFocusChangeListener { change ->
                when (change) {
                    AudioManager.AUDIOFOCUS_GAIN -> hold(false)
                    AudioManager.AUDIOFOCUS_LOSS, AudioManager.AUDIOFOCUS_LOSS_TRANSIENT -> hold(true)
                }
            }
            .build()

        wakeLock = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "BlueSpeaker:playing")
        val wifi = applicationContext.getSystemService(WifiManager::class.java)
        // Low latency only works with the screen on, high performance covers the screen being off.
        @Suppress("DEPRECATION")
        wifiLocks += wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "BlueSpeaker")
        if (Build.VERSION.SDK_INT >= 29) wifiLocks += wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "BlueSpeaker")
        multicastLock = wifi.createMulticastLock("BlueSpeaker")

        getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel(CHANNEL, "Playing", NotificationManager.IMPORTANCE_LOW))
        registerReceiver(headphonesUnplugged, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY))
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_CONNECT -> connect()
            ACTION_RESUME -> if (client != null) resume() else stopSelf()
            else -> stopSelf()
        }
        return START_NOT_STICKY
    }

    private fun connect() {
        val laptop = next ?: return stopSelf()
        client?.stop()
        show("Looking for ${laptop.name}")
        if (!wakeLock.isHeld) {
            wakeLock.acquire()
            wifiLocks.forEach { it.acquire() }
            multicastLock.acquire()
        }
        if (Speaker.output == null) Speaker.output = AudioOutput(this, Speaker.playout)
        resume()

        val store = LaptopStore.get(this)
        val name = Settings.Global.getString(contentResolver, Settings.Global.DEVICE_NAME) ?: Build.MODEL
        lateinit var mine: SpeakerClient
        val listener = object : SpeakerListener {
            // After switching laptops, the old connection may still have something to say.
            private fun ifCurrent(action: () -> Unit) = post { if (client === mine) action() }

            override fun onSearching(again: Boolean) = ifCurrent {
                show(if (again) "Reconnecting to ${laptop.name}" else "Looking for ${laptop.name}")
                Speaker.update { it.copy(phase = if (again) Phase.RECONNECTING else Phase.SEARCHING, laptop = laptop.name, problem = null) }
            }

            override fun onConnected(laptopName: String, address: InetSocketAddress) = ifCurrent {
                // Save only now, so a code that never worked leaves nothing behind.
                val found = listOf(address.address.hostAddress!!)
                store.save(Laptop(laptop.id, laptop.secret, laptopName, (found + laptop.addresses).distinct().take(5), address.port))
                show("Playing sound from $laptopName")
                Speaker.update { it.copy(phase = Phase.CONNECTED, laptop = laptopName, problem = null) }
            }

            override fun onStopped(reason: StopReason) = ifCurrent {
                if (reason == StopReason.REMOVED || reason == StopReason.UNKNOWN_KEY) store.remove(LaptopStore.encode(laptop.id))
                Speaker.update { it.copy(phase = Phase.OFF, problem = reason.name) }
                stopSelf()
            }
        }
        mine = SpeakerClient(laptop, store.phoneId, name, Speaker.playout, listener, MediaVolume(audio), LocalNetwork(this)::openSocket)
        val previous = client
        client = mine
        thread(name = "Network") {
            previous?.join()
            mine.run()
        }
    }

    private fun post(action: () -> Unit) {
        Handler(mainLooper).post(action)
    }

    /** Goes quiet, or starts again. Sound keeps arriving, so it resumes at the right place. */
    private fun hold(held: Boolean) {
        Speaker.output?.held = held
        Speaker.update { it.copy(held = held) }
    }

    private fun resume() {
        hold(audio.requestAudioFocus(focus) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED)
    }

    private fun show(text: String) {
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, SpeakerService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE)
        val notification = Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle("Blue Speaker")
            .setContentText(text)
            .setContentIntent(open)
            .setOngoing(true)
            .addAction(Notification.Action.Builder(null, "Disconnect", stop).build())
            .build()
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK)
        } else {
            startForeground(1, notification)
        }
    }

    override fun onDestroy() {
        client?.stop()
        client = null
        Speaker.output?.stop()
        Speaker.output = null
        audio.abandonAudioFocusRequest(focus)
        if (wakeLock.isHeld) {
            wakeLock.release()
            wifiLocks.forEach { it.release() }
            multicastLock.release()
        }
        unregisterReceiver(headphonesUnplugged)
        Speaker.update { it.copy(phase = Phase.OFF, held = false) }
        super.onDestroy()
    }

    companion object {
        private const val CHANNEL = "playing"
        private const val ACTION_CONNECT = "connect"
        private const val ACTION_RESUME = "resume"
        private const val ACTION_STOP = "stop"

        /** The laptop to connect to. Kept here because a pairing key should not travel inside an Intent. */
        private var next: Laptop? = null

        fun connect(context: Context, laptop: Laptop) {
            next = laptop
            context.startForegroundService(Intent(context, SpeakerService::class.java).setAction(ACTION_CONNECT))
        }

        fun resume(context: Context) {
            context.startService(Intent(context, SpeakerService::class.java).setAction(ACTION_RESUME))
        }

        fun disconnect(context: Context) {
            context.stopService(Intent(context, SpeakerService::class.java))
        }
    }
}
