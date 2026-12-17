package com.gannet.downloader

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat

class DownloadForegroundService : Service() {
    companion object {
        const val CHANNEL_ID = "downloads"
        const val CHANNEL_NAME = "Downloads"
        const val NOTIFICATION_ID = 1001

        const val ACTION_START = "com.gannet.downloader.ACTION_START"
        const val ACTION_UPDATE = "com.gannet.downloader.ACTION_UPDATE"
        const val ACTION_STOP = "com.gannet.downloader.ACTION_STOP"

        const val EXTRA_ACTIVE_COUNT = "extra_active_count"
        const val EXTRA_SINGLE_ID = "extra_single_id"
        const val EXTRA_SINGLE_FILE_NAME = "extra_single_file_name"
        const val EXTRA_PERCENT = "extra_percent"
        const val EXTRA_SUBTITLE = "extra_subtitle"
        const val EXTRA_PAUSED = "extra_paused"

        private const val REQUEST_CODE_PAUSE = 1
        private const val REQUEST_CODE_RESUME = 2
        private const val REQUEST_CODE_CANCEL = 3
        private const val REQUEST_CODE_PAUSE_ALL = 4
        private const val REQUEST_CODE_CANCEL_ALL = 5

        @Volatile
        var isRunning: Boolean = false

        fun ensureChannel(context: Context) {
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) {
                return
            }
            val manager = context.getSystemService(NotificationManager::class.java) ?: return
            if (manager.getNotificationChannel(CHANNEL_ID) != null) {
                return
            }
            val channel = NotificationChannel(
                CHANNEL_ID,
                CHANNEL_NAME,
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                setSound(null, null)
                enableVibration(false)
                setShowBadge(false)
            }
            manager.createNotificationChannel(channel)
        }

        fun buildLaunchAppPendingIntent(context: Context): PendingIntent {
            val launchIntent = Intent(context, MainActivity::class.java).apply {
                action = Intent.ACTION_MAIN
                addCategory(Intent.CATEGORY_LAUNCHER)
                flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED
            }
            return PendingIntent.getActivity(
                context,
                0,
                launchIntent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
            )
        }
    }

    private var isForeground: Boolean = false

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        ensureChannel(this)
        when (intent?.action) {
            ACTION_START -> {
                isRunning = true
                val notification = buildNotification(intent)
                startForegroundCompat(notification)
            }
            ACTION_UPDATE -> {
                val activeCount = intent.getIntExtra(EXTRA_ACTIVE_COUNT, 1)
                if (activeCount <= 0) {
                    stopForegroundAndSelf()
                    return START_NOT_STICKY
                }
                isRunning = true
                val notification = buildNotification(intent)
                if (!isForeground) {
                    startForegroundCompat(notification)
                } else {
                    notifySafely(notification)
                }
            }
            ACTION_STOP -> {
                stopForegroundAndSelf()
            }
            else -> {
                stopForegroundAndSelf()
            }
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        isForeground = false
        isRunning = false
        super.onDestroy()
    }

    private fun startForegroundCompat(notification: Notification) {
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                startForeground(
                    NOTIFICATION_ID,
                    notification,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC,
                )
            } else {
                startForeground(NOTIFICATION_ID, notification)
            }
            isForeground = true
        } catch (_: SecurityException) {
            isForeground = false
        } catch (_: Exception) {
            isForeground = false
        }
    }

    private fun stopForegroundAndSelf() {
        isForeground = false
        isRunning = false
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
                stopForeground(STOP_FOREGROUND_REMOVE)
            } else {
                @Suppress("DEPRECATION")
                stopForeground(true)
            }
        } catch (_: Exception) {
            // Ignore if the service was not promoted to foreground.
        }
        stopSelf()
    }

    private fun notifySafely(notification: Notification) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) !=
            PackageManager.PERMISSION_GRANTED
        ) {
            return
        }
        try {
            NotificationManagerCompat.from(this).notify(NOTIFICATION_ID, notification)
        } catch (_: SecurityException) {
            // Notification permission denied or revoked; keep service alive.
        } catch (_: Exception) {
            // Ignore notification manager failures.
        }
    }

    private fun buildNotification(intent: Intent?): Notification {
        val activeCount = intent?.getIntExtra(EXTRA_ACTIVE_COUNT, 1) ?: 1
        val singleId = intent?.getStringExtra(EXTRA_SINGLE_ID)?.takeIf { it.isNotBlank() }
        val singleFileName =
            intent?.getStringExtra(EXTRA_SINGLE_FILE_NAME)?.takeIf { it.isNotBlank() }
        val percent = intent?.getIntExtra(EXTRA_PERCENT, -1) ?: -1
        val subtitle = intent?.getStringExtra(EXTRA_SUBTITLE)?.takeIf { it.isNotBlank() }
        val isPaused = intent?.getBooleanExtra(EXTRA_PAUSED, false) ?: false

        val isMultiple = activeCount > 1
        val title = if (isMultiple) {
            "Downloading $activeCount files"
        } else {
            singleFileName ?: "Downloading"
        }
        val contentText = if (isMultiple) {
            subtitle ?: "$activeCount downloads"
        } else {
            subtitle ?: if (percent >= 0) "$percent%" else "Downloading..."
        }
        val indeterminate = isMultiple || percent < 0

        val builder = NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setContentTitle(title)
            .setContentText(contentText)
            .setContentIntent(buildLaunchAppPendingIntent(this))
            .setOnlyAlertOnce(true)
            .setOngoing(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_PROGRESS)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setProgress(
                if (indeterminate) 0 else 100,
                if (indeterminate) 0 else percent.coerceIn(0, 100),
                indeterminate,
            )

        if (!isMultiple && singleId != null) {
            if (isPaused) {
                builder.addAction(
                    0,
                    "Resume",
                    buildActionPendingIntent(REQUEST_CODE_RESUME, "resume", singleId),
                )
            } else {
                builder.addAction(
                    0,
                    "Pause",
                    buildActionPendingIntent(REQUEST_CODE_PAUSE, "pause", singleId),
                )
            }
            builder.addAction(
                0,
                "Cancel",
                buildActionPendingIntent(REQUEST_CODE_CANCEL, "cancel", singleId),
            )
        } else if (isMultiple) {
            builder.addAction(
                0,
                "Pause all",
                buildActionPendingIntent(REQUEST_CODE_PAUSE_ALL, "pauseAll", null),
            )
            builder.addAction(
                0,
                "Cancel all",
                buildActionPendingIntent(REQUEST_CODE_CANCEL_ALL, "cancelAll", null),
            )
        }

        return builder.build()
    }

    private fun buildActionPendingIntent(
        requestCode: Int,
        action: String,
        downloadId: String?,
    ): PendingIntent {
        val intent = Intent(this, DownloadActionReceiver::class.java).apply {
            this.action = DownloadActionReceiver.ACTION_DOWNLOAD_CONTROL
            putExtra(DownloadActionReceiver.EXTRA_ACTION, action)
            if (downloadId != null) {
                putExtra(DownloadActionReceiver.EXTRA_ID, downloadId)
            }
        }
        return PendingIntent.getBroadcast(
            this,
            requestCode,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }
}
