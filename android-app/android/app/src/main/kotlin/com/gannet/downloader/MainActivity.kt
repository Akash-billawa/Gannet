package com.gannet.downloader

import android.Manifest
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.ContentValues
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.provider.Settings
import androidx.core.app.ActivityCompat
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.EventChannel
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.util.Collections
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException

class MainActivity : FlutterActivity() {
    companion object {
        private const val CHANNEL_NAME = "com.gannet.downloader/storage"
        private const val METHOD_SAVE_TO_DOWNLOADS = "saveToDownloads"
        private const val METHOD_OPEN_FILE = "openFile"
        private const val METHOD_SHARE_FILE = "shareFile"
        private const val METHOD_SHARE_TEXT = "shareText"
        private const val METHOD_OPEN_APP_SETTINGS = "openAppSettings"
        private const val METHOD_FILE_EXISTS = "fileExists"
        private const val METHOD_INSTALL_APK = "installApk"
        private const val ERROR_SAVE_FAILED = "save_failed"
        private const val ERROR_OPEN_FAILED = "open_failed"
        private const val ERROR_SHARE_FAILED = "share_failed"
        private const val ERROR_INSTALL_FAILED = "install_failed"
        private const val GANNET_SUBDIR = "Gannet"
        private const val REQUEST_WRITE_EXTERNAL_STORAGE = 4407
        private const val NOTIFICATIONS_CHANNEL_NAME = "com.gannet.downloader/notifications"
        private const val NOTIFICATIONS_ACTIONS_CHANNEL_NAME =
            "com.gannet.downloader/notifications/actions"
        private const val METHOD_ENSURE_PERMISSION = "ensurePermission"
        private const val METHOD_START_FOREGROUND = "start"
        private const val METHOD_UPDATE_PROGRESS = "update"
        private const val METHOD_STOP_FOREGROUND = "stop"
        private const val METHOD_SHOW_FINISHED = "finished"
        private const val REQUEST_POST_NOTIFICATIONS = 4408
        private const val SHARE_CHANNEL_NAME = "com.gannet.downloader/share"
        private const val SHARE_EVENTS_CHANNEL_NAME = "com.gannet.downloader/share/events"
        private const val METHOD_CONSUME_INITIAL = "consumeInitial"
    }

    private data class PendingShare(
        val text: String,
        val fromView: Boolean,
    ) {
        fun toMap(): Map<String, Any> {
            val map = HashMap<String, Any>(2)
            map["text"] = text
            map["fromView"] = fromView
            return map
        }
    }

    private data class PendingSaveRequest(
        val tempPath: String,
        val fileName: String,
        val mimeType: String,
        val result: MethodChannel.Result,
    )

    private val ioExecutor: ExecutorService = Executors.newSingleThreadExecutor()
    private val pendingSaves: MutableList<PendingSaveRequest> =
        Collections.synchronizedList(mutableListOf())
    private var pendingNotificationPermissionResult: MethodChannel.Result? = null
    private var actionEventSink: EventChannel.EventSink? = null
    private var actionBusListener: ((String, String?) -> Unit)? = null
    private var pendingInitialShare: PendingShare? = null
    private var shareEventSink: EventChannel.EventSink? = null

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        pendingInitialShare = parseShareIntent(intent)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, CHANNEL_NAME)
            .setMethodCallHandler { call, result ->
                when (call.method) {
                    METHOD_SAVE_TO_DOWNLOADS -> handleSaveToDownloads(call, result)
                    METHOD_OPEN_FILE -> handleOpenFile(call, result)
                    METHOD_SHARE_FILE -> handleShareFile(call, result)
                    METHOD_SHARE_TEXT -> handleShareText(call, result)
                    METHOD_OPEN_APP_SETTINGS -> handleOpenAppSettings(result)
                    METHOD_FILE_EXISTS -> handleFileExists(call, result)
                    METHOD_INSTALL_APK -> handleInstallApk(call, result)
                    else -> result.notImplemented()
                }
            }

        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, NOTIFICATIONS_CHANNEL_NAME)
            .setMethodCallHandler { call, result ->
                when (call.method) {
                    METHOD_ENSURE_PERMISSION -> handleEnsureNotificationPermission(result)
                    METHOD_START_FOREGROUND -> handleStartNotificationService(result)
                    METHOD_UPDATE_PROGRESS -> handleUpdateNotificationService(call, result)
                    METHOD_STOP_FOREGROUND -> handleStopNotificationService(result)
                    METHOD_SHOW_FINISHED -> handleShowFinishedNotification(call, result)
                    else -> result.notImplemented()
                }
            }

        EventChannel(
            flutterEngine.dartExecutor.binaryMessenger,
            NOTIFICATIONS_ACTIONS_CHANNEL_NAME,
        ).setStreamHandler(
            object : EventChannel.StreamHandler {
                override fun onListen(arguments: Any?, events: EventChannel.EventSink?) {
                    actionEventSink = events
                    val listener: (String, String?) -> Unit = { action, id ->
                        runOnUiThread {
                            val sink = actionEventSink ?: return@runOnUiThread
                            val payload = HashMap<String, Any?>(2)
                            payload["action"] = action
                            payload["downloadId"] = id
                            sink.success(payload)
                        }
                    }
                    actionBusListener = listener
                    DownloadActionBus.registerListener(listener)
                }

                override fun onCancel(arguments: Any?) {
                    DownloadActionBus.unregisterListener(actionBusListener)
                    actionBusListener = null
                    actionEventSink = null
                }
            },
        )

        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, SHARE_CHANNEL_NAME)
            .setMethodCallHandler { call, result ->
                when (call.method) {
                    METHOD_CONSUME_INITIAL -> {
                        val pending = pendingInitialShare
                        pendingInitialShare = null
                        result.success(pending?.toMap())
                    }
                    else -> result.notImplemented()
                }
            }

        EventChannel(
            flutterEngine.dartExecutor.binaryMessenger,
            SHARE_EVENTS_CHANNEL_NAME,
        ).setStreamHandler(
            object : EventChannel.StreamHandler {
                override fun onListen(arguments: Any?, events: EventChannel.EventSink?) {
                    shareEventSink = events
                }

                override fun onCancel(arguments: Any?) {
                    shareEventSink = null
                }
            },
        )
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        val share = parseShareIntent(intent) ?: return
        val sink = shareEventSink
        if (sink != null) {
            runOnUiThread {
                shareEventSink?.success(share.toMap())
            }
        } else {
            pendingInitialShare = share
        }
    }

    override fun onDestroy() {
        DownloadActionBus.unregisterListener(actionBusListener)
        actionBusListener = null
        actionEventSink = null
        shareEventSink = null
        pendingInitialShare = null
        pendingNotificationPermissionResult = null
        synchronized(pendingSaves) {
            pendingSaves.clear()
        }
        ioExecutor.shutdown()
        super.onDestroy()
    }

    override fun onRequestPermissionsResult(
        requestCode: Int,
        permissions: Array<out String>,
        grantResults: IntArray,
    ) {
        if (requestCode == REQUEST_POST_NOTIFICATIONS) {
            val granted = grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED
            val pending = pendingNotificationPermissionResult
            pendingNotificationPermissionResult = null
            pending?.success(granted)
            return
        }
        if (requestCode != REQUEST_WRITE_EXTERNAL_STORAGE) {
            super.onRequestPermissionsResult(requestCode, permissions, grantResults)
            return
        }
        val granted = grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED
        val drained = synchronized(pendingSaves) {
            val copy = pendingSaves.toList()
            pendingSaves.clear()
            copy
        }
        for (item in drained) {
            try {
                ioExecutor.execute {
                    saveLegacy(
                        tempPath = item.tempPath,
                        fileName = item.fileName,
                        mimeType = item.mimeType,
                        result = item.result,
                        usePublic = granted,
                    )
                }
            } catch (_: RejectedExecutionException) {
                replyError(item.result, "Storage executor rejected save request.")
            }
        }
    }

    private fun handleSaveToDownloads(call: MethodCall, result: MethodChannel.Result) {
        val args = call.arguments as? Map<*, *>
        val tempPath = args?.get("tempPath") as? String
        val fileName = args?.get("fileName") as? String
        val mimeType = args?.get("mimeType") as? String

        if (tempPath.isNullOrBlank() || tempPath.contains('\u0000')) {
            replyError(result, "Invalid tempPath argument.")
            return
        }
        val validatedFileName = fileName?.takeIf { isValidFileName(it) } ?: run {
            replyError(result, "Invalid fileName argument.")
            return
        }
        if (mimeType.isNullOrBlank() || mimeType.contains('\u0000')) {
            replyError(result, "Invalid mimeType argument.")
            return
        }

        if (ioExecutor.isShutdown) {
            replyError(result, "Storage executor has been shut down.")
            return
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            try {
                ioExecutor.execute {
                    saveFileToMediaStore(
                        tempPath = tempPath,
                        fileName = validatedFileName,
                        mimeType = mimeType,
                        result = result,
                    )
                }
            } catch (_: RejectedExecutionException) {
                replyError(result, "Storage executor rejected save request.")
            }
            return
        }

        if (checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) ==
            PackageManager.PERMISSION_GRANTED
        ) {
            try {
                ioExecutor.execute {
                    saveLegacy(
                        tempPath = tempPath,
                        fileName = validatedFileName,
                        mimeType = mimeType,
                        result = result,
                        usePublic = true,
                    )
                }
            } catch (_: RejectedExecutionException) {
                replyError(result, "Storage executor rejected save request.")
            }
        } else {
            synchronized(pendingSaves) {
                pendingSaves.add(
                    PendingSaveRequest(
                        tempPath = tempPath,
                        fileName = validatedFileName,
                        mimeType = mimeType,
                        result = result,
                    ),
                )
            }
            requestPermissions(
                arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE),
                REQUEST_WRITE_EXTERNAL_STORAGE,
            )
        }
    }

    private fun saveLegacy(
        tempPath: String,
        fileName: String,
        mimeType: String,
        result: MethodChannel.Result,
        usePublic: Boolean,
    ) {
        val source = File(tempPath)
        if (!source.exists() || !source.isFile) {
            replyError(result, "Source file does not exist or is not a regular file.")
            return
        }

        @Suppress("DEPRECATION")
        val baseDir = if (usePublic) {
            Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
        } else {
            getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS)
                ?: File(applicationContext.filesDir, Environment.DIRECTORY_DOWNLOADS)
        }
        val targetDir = File(baseDir, GANNET_SUBDIR)
        if (!targetDir.exists() && !targetDir.mkdirs()) {
            replyError(result, "Failed to create download folder.")
            return
        }

        var target = File(targetDir, fileName)
        if (target.exists()) {
            val dotIndex = fileName.lastIndexOf('.')
            val stem = if (dotIndex > 0) fileName.substring(0, dotIndex) else fileName
            val ext = if (dotIndex > 0) fileName.substring(dotIndex) else ""
            var resolved: File? = null
            for (n in 1..999) {
                val candidate = File(targetDir, "$stem ($n)$ext")
                if (!candidate.exists()) {
                    resolved = candidate
                    break
                }
            }
            if (resolved == null) {
                replyError(result, "Failed to save file to Downloads.")
                return
            }
            target = resolved
        }

        try {
            FileInputStream(source).use { input ->
                FileOutputStream(target).use { out ->
                    input.copyTo(out)
                    out.flush()
                }
            }
            val displayPath = if (usePublic) {
                "Download/$GANNET_SUBDIR/${target.name}"
            } else {
                target.absolutePath
            }
            val fileUri = try {
                FileProvider.getUriForFile(
                    applicationContext,
                    "${applicationContext.packageName}.fileprovider",
                    target,
                ).toString()
            } catch (_: Exception) {
                null
            }
            replySuccess(result, buildSavedPayload(displayPath, fileUri))
        } catch (e: Exception) {
            try {
                if (target.exists()) {
                    target.delete()
                }
            } catch (_: Exception) {
                // Best-effort cleanup of partial target file.
            }
            val message = e.message?.takeIf { it.isNotBlank() }
                ?: "Failed to save file to Downloads."
            replyError(result, message)
        }
    }

    private fun saveFileToMediaStore(
        tempPath: String,
        fileName: String,
        mimeType: String,
        result: MethodChannel.Result,
    ) {
        val sourceFile = File(tempPath)
        if (!sourceFile.exists() || !sourceFile.isFile) {
            replyError(result, "Source file does not exist or is not a regular file.")
            return
        }

        val resolver = applicationContext.contentResolver
        val relativePath = "${Environment.DIRECTORY_DOWNLOADS}/$GANNET_SUBDIR"
        val pendingValues = ContentValues().apply {
            put(MediaStore.Downloads.DISPLAY_NAME, fileName)
            put(MediaStore.Downloads.MIME_TYPE, mimeType)
            put(MediaStore.Downloads.RELATIVE_PATH, relativePath)
            put(MediaStore.Downloads.IS_PENDING, 1)
        }

        var insertedUri: Uri? = null
        try {
            insertedUri = resolver.insert(
                MediaStore.Downloads.EXTERNAL_CONTENT_URI,
                pendingValues,
            ) ?: throw IOException("MediaStore returned null URI on insert.")

            val outputStream = resolver.openOutputStream(insertedUri)
                ?: throw IOException("Failed to open output stream for MediaStore item.")

            outputStream.use { out ->
                FileInputStream(sourceFile).use { input ->
                    input.copyTo(out)
                    out.flush()
                }
            }

            val finalizeValues = ContentValues().apply {
                put(MediaStore.Downloads.IS_PENDING, 0)
            }
            val updatedRows = resolver.update(insertedUri, finalizeValues, null, null)
            if (updatedRows <= 0) {
                throw IOException("Failed to clear pending state on MediaStore item.")
            }

            val actualFileName = resolver.query(
                insertedUri,
                arrayOf(MediaStore.Downloads.DISPLAY_NAME),
                null,
                null,
                null,
            )?.use { cursor ->
                if (cursor.moveToFirst()) cursor.getString(0) else null
            }?.takeIf { it.isNotBlank() } ?: fileName
            replySuccess(
                result,
                buildSavedPayload(
                    path = "Download/$GANNET_SUBDIR/$actualFileName",
                    uri = insertedUri.toString(),
                ),
            )
        } catch (e: Exception) {
            if (insertedUri != null) {
                try {
                    resolver.delete(insertedUri, null, null)
                } catch (_: Exception) {
                    // Best-effort cleanup of pending MediaStore row.
                }
            }
            val message = e.message?.takeIf { it.isNotBlank() }
                ?: "Failed to save file to Downloads."
            replyError(result, message)
        }
    }

    private fun handleOpenFile(call: MethodCall, result: MethodChannel.Result) {
        val args = call.arguments as? Map<*, *>
        val parsedUri = parseSupportedUri(args?.get("uri") as? String) ?: run {
            replyError(result, "Invalid or unsupported file URI.", ERROR_OPEN_FAILED)
            return
        }
        val mimeType = args?.get("mimeType") as? String

        try {
            val resolvedType = resolveMimeType(parsedUri, mimeType)
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(parsedUri, resolvedType)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            startActivity(intent)
            replySuccess(result, null)
        } catch (e: ActivityNotFoundException) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "No app found to open this file.",
                ERROR_OPEN_FAILED,
            )
        } catch (e: SecurityException) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Permission denied opening file.",
                ERROR_OPEN_FAILED,
            )
        } catch (e: Exception) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Failed to open file.",
                ERROR_OPEN_FAILED,
            )
        }
    }

    private fun handleShareFile(call: MethodCall, result: MethodChannel.Result) {
        val args = call.arguments as? Map<*, *>
        val parsedUri = parseSupportedUri(args?.get("uri") as? String) ?: run {
            replyError(result, "Invalid or unsupported file URI.", ERROR_SHARE_FAILED)
            return
        }
        val mimeType = args?.get("mimeType") as? String

        try {
            val resolvedType = resolveMimeType(parsedUri, mimeType)
            val shareIntent = Intent(Intent.ACTION_SEND).apply {
                type = resolvedType
                putExtra(Intent.EXTRA_STREAM, parsedUri)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            val chooser = Intent.createChooser(shareIntent, null).apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            startActivity(chooser)
            replySuccess(result, null)
        } catch (e: Exception) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Failed to share file.",
                ERROR_SHARE_FAILED,
            )
        }
    }

    private fun handleShareText(call: MethodCall, result: MethodChannel.Result) {
        val args = call.arguments as? Map<*, *>
        val text = args?.get("text") as? String
        if (text.isNullOrBlank()) {
            replyError(result, "Text to share must not be empty.", ERROR_SHARE_FAILED)
            return
        }

        try {
            val shareIntent = Intent(Intent.ACTION_SEND).apply {
                type = "text/plain"
                putExtra(Intent.EXTRA_TEXT, text)
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            val chooser = Intent.createChooser(shareIntent, null).apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            startActivity(chooser)
            replySuccess(result, null)
        } catch (e: Exception) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Failed to share text.",
                ERROR_SHARE_FAILED,
            )
        }
    }

    private fun handleOpenAppSettings(result: MethodChannel.Result) {
        try {
            val intent = Intent(
                Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                Uri.fromParts("package", packageName, null),
            )
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            startActivity(intent)
            replySuccess(result, null)
        } catch (e: Exception) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Could not open app settings.",
                ERROR_OPEN_FAILED,
            )
        }
    }

    private fun handleFileExists(call: MethodCall, result: MethodChannel.Result) {
        val args = call.arguments as? Map<*, *>
        val uriStr = (args?.get("uri") as? String)?.trim()
        if (uriStr.isNullOrEmpty()) {
            replySuccess(result, false)
            return
        }
        val uri = try {
            Uri.parse(uriStr)
        } catch (_: Exception) {
            replySuccess(result, false)
            return
        }
        val exists = when (uri.scheme?.lowercase()) {
            "content" -> try {
                contentResolver.openFileDescriptor(uri, "r")?.use { true } ?: false
            } catch (_: Exception) {
                false
            }
            "file" -> uri.path?.let { File(it).exists() } ?: false
            else -> false
        }
        replySuccess(result, exists)
    }

    private fun handleInstallApk(call: MethodCall, result: MethodChannel.Result) {
        val args = call.arguments as? Map<*, *>
        val path = args?.get("path") as? String
        if (path.isNullOrBlank()) {
            replyError(result, "Missing APK path.", ERROR_INSTALL_FAILED)
            return
        }

        val file = File(path)
        if (!file.exists() || !file.isFile) {
            replyError(result, "APK file not found.", ERROR_INSTALL_FAILED)
            return
        }

        try {
            val uri = FileProvider.getUriForFile(
                applicationContext,
                "${applicationContext.packageName}.fileprovider",
                file,
            )
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, "application/vnd.android.package-archive")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            val candidates = packageManager.queryIntentActivities(intent, 0)
            val installer = candidates.firstOrNull {
                it.activityInfo.packageName.contains("packageinstaller", ignoreCase = true)
            }
            if (installer != null) {
                intent.component = ComponentName(
                    installer.activityInfo.packageName,
                    installer.activityInfo.name,
                )
            }
            startActivity(intent)
            replySuccess(result, true)
        } catch (e: ActivityNotFoundException) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "No installer found for this APK.",
                ERROR_INSTALL_FAILED,
            )
        } catch (e: SecurityException) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Permission denied starting installer.",
                ERROR_INSTALL_FAILED,
            )
        } catch (e: Exception) {
            replyError(
                result,
                e.message?.takeIf { it.isNotBlank() } ?: "Could not start the installer.",
                ERROR_INSTALL_FAILED,
            )
        }
    }

    private fun handleEnsureNotificationPermission(result: MethodChannel.Result) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) {
            result.success(true)
            return
        }
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) ==
            PackageManager.PERMISSION_GRANTED
        ) {
            result.success(true)
            return
        }
        if (pendingNotificationPermissionResult != null) {
            result.success(false)
            return
        }
        pendingNotificationPermissionResult = result
        ActivityCompat.requestPermissions(
            this,
            arrayOf(Manifest.permission.POST_NOTIFICATIONS),
            REQUEST_POST_NOTIFICATIONS,
        )
    }

    private fun handleStartNotificationService(result: MethodChannel.Result) {
        try {
            val intent = Intent(this, DownloadForegroundService::class.java).apply {
                action = DownloadForegroundService.ACTION_START
            }
            ContextCompat.startForegroundService(this, intent)
        } catch (_: Exception) {
            // Do not crash if the system restricts foreground service start.
        }
        result.success(null)
    }

    private fun handleUpdateNotificationService(
        call: MethodCall,
        result: MethodChannel.Result,
    ) {
        val args = call.arguments as? Map<*, *>
        val activeCount = (args?.get("activeCount") as? Number)?.toInt() ?: 0
        if (activeCount <= 0) {
            handleStopNotificationService(result)
            return
        }
        val singleId = args?.get("singleId") as? String
        val singleFileName = args?.get("singleFileName") as? String
        val percent = (args?.get("percent") as? Number)?.toInt() ?: -1
        val subtitle = args?.get("subtitle") as? String

        try {
            val intent = Intent(this, DownloadForegroundService::class.java).apply {
                action = DownloadForegroundService.ACTION_UPDATE
                putExtra(DownloadForegroundService.EXTRA_ACTIVE_COUNT, activeCount)
                putExtra(DownloadForegroundService.EXTRA_SINGLE_ID, singleId)
                putExtra(DownloadForegroundService.EXTRA_SINGLE_FILE_NAME, singleFileName)
                putExtra(DownloadForegroundService.EXTRA_PERCENT, percent)
                putExtra(DownloadForegroundService.EXTRA_SUBTITLE, subtitle)
            }
            ContextCompat.startForegroundService(this, intent)
        } catch (_: Exception) {
            // Do not crash if the system restricts foreground service updates.
        }
        result.success(null)
    }

    private fun handleStopNotificationService(result: MethodChannel.Result) {
        try {
            if (DownloadForegroundService.isRunning) {
                val intent = Intent(this, DownloadForegroundService::class.java).apply {
                    action = DownloadForegroundService.ACTION_STOP
                }
                startService(intent)
            } else {
                stopService(Intent(this, DownloadForegroundService::class.java))
            }
        } catch (_: Exception) {
            try {
                stopService(Intent(this, DownloadForegroundService::class.java))
            } catch (_: Exception) {
                // Best-effort service stop.
            }
        }
        result.success(null)
    }

    private fun handleShowFinishedNotification(
        call: MethodCall,
        result: MethodChannel.Result,
    ) {
        val args = call.arguments as? Map<*, *>
        val downloadId = (args?.get("downloadId") as? String).orEmpty()
        val fileName = (args?.get("fileName") as? String)
            ?.takeIf { it.isNotBlank() }
            ?: "Download"
        val success = args?.get("success") as? Boolean ?: false
        val error = args?.get("error") as? String

        DownloadForegroundService.ensureChannel(this)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) !=
            PackageManager.PERMISSION_GRANTED
        ) {
            result.success(null)
            return
        }

        val notificationId = 2000 + (downloadId.hashCode() and 0x7fffffff) % 100000
        val title = if (success) "Download complete" else "Download failed"
        val body = if (success) {
            fileName
        } else if (!error.isNullOrBlank()) {
            "$fileName · $error"
        } else {
            fileName
        }
        val icon = if (success) {
            android.R.drawable.stat_sys_download_done
        } else {
            android.R.drawable.stat_notify_error
        }

        val builder = NotificationCompat.Builder(this, DownloadForegroundService.CHANNEL_ID)
            .setSmallIcon(icon)
            .setContentTitle(title)
            .setContentText(body)
            .setContentIntent(DownloadForegroundService.buildLaunchAppPendingIntent(this))
            .setAutoCancel(true)
            .setOngoing(false)
            .setPriority(NotificationCompat.PRIORITY_LOW)

        if (!success) {
            builder.setStyle(NotificationCompat.BigTextStyle().bigText(body))
        }

        try {
            NotificationManagerCompat.from(this).notify(notificationId, builder.build())
        } catch (_: SecurityException) {
            // Permission denied or revoked; ignore cleanly.
        } catch (_: Exception) {
            // Ignore notification posting failures.
        }
        result.success(null)
    }

    private fun parseShareIntent(intent: Intent?): PendingShare? {
        if (intent == null) {
            return null
        }
        if ((intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY) != 0) {
            return null
        }
        return when (intent.action) {
            Intent.ACTION_SEND -> {
                val mimeType = intent.type?.lowercase()
                if (mimeType != "text/plain" && mimeType?.startsWith("text/plain;") != true) {
                    return null
                }
                val text = try {
                    intent.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString()
                } catch (_: Exception) {
                    null
                }
                if (text.isNullOrBlank()) {
                    return null
                }
                PendingShare(text = text, fromView = false)
            }
            Intent.ACTION_VIEW -> {
                val uri = intent.data ?: return null
                val scheme = uri.scheme?.lowercase()
                if (scheme != "http" && scheme != "https") {
                    return null
                }
                val text = uri.toString()
                if (text.isBlank()) {
                    return null
                }
                PendingShare(text = text, fromView = true)
            }
            else -> null
        }
    }

    private fun parseSupportedUri(rawUri: String?): Uri? {
        if (rawUri.isNullOrBlank()) {
            return null
        }
        val parsed = try {
            Uri.parse(rawUri.trim())
        } catch (_: Exception) {
            return null
        }
        val scheme = parsed.scheme?.lowercase()
        if (scheme != "content" && scheme != "file") {
            return null
        }
        return parsed
    }

    private fun resolveMimeType(uri: Uri, mimeType: String?): String {
        val explicit = mimeType?.takeIf { it.isNotBlank() }
        if (explicit != null) {
            return explicit
        }
        val detected = try {
            contentResolver.getType(uri)
        } catch (_: Exception) {
            null
        }
        return detected?.takeIf { it.isNotBlank() } ?: "application/octet-stream"
    }

    private fun buildSavedPayload(path: String, uri: String?): Map<String, Any> {
        val payload = HashMap<String, Any>(2)
        payload["path"] = path
        if (!uri.isNullOrBlank()) {
            payload["uri"] = uri
        }
        return payload
    }

    private fun isValidFileName(fileName: String?): Boolean {
        if (fileName == null || fileName.isBlank()) {
            return false
        }
        val trimmed = fileName.trim()
        if (trimmed == "." || trimmed == "..") {
            return false
        }
        if (fileName.contains('/') || fileName.contains('\\') || fileName.contains('\u0000')) {
            return false
        }
        return true
    }

    private fun replySuccess(result: MethodChannel.Result, value: Any?) {
        runOnUiThread {
            result.success(value)
        }
    }

    private fun replyError(
        result: MethodChannel.Result,
        message: String,
        code: String = ERROR_SAVE_FAILED,
    ) {
        runOnUiThread {
            result.error(code, message, null)
        }
    }
}
