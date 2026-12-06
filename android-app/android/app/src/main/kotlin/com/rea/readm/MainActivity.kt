package com.rea.readm

import android.Manifest
import android.content.ContentValues
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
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
        private const val CHANNEL_NAME = "com.rea.readm/storage"
        private const val METHOD_SAVE_TO_DOWNLOADS = "saveToDownloads"
        private const val ERROR_SAVE_FAILED = "save_failed"
        private const val GANNET_SUBDIR = "Gannet"
        private const val REQUEST_WRITE_EXTERNAL_STORAGE = 4407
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

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, CHANNEL_NAME)
            .setMethodCallHandler { call, result ->
                if (call.method == METHOD_SAVE_TO_DOWNLOADS) {
                    handleSaveToDownloads(call, result)
                } else {
                    result.notImplemented()
                }
            }
    }

    override fun onDestroy() {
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
            if (usePublic) {
                replySuccess(result, "Download/$GANNET_SUBDIR/${target.name}")
            } else {
                replySuccess(result, target.absolutePath)
            }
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
            replySuccess(result, "Download/$GANNET_SUBDIR/$actualFileName")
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

    private fun replySuccess(result: MethodChannel.Result, path: String) {
        runOnUiThread {
            result.success(path)
        }
    }

    private fun replyError(result: MethodChannel.Result, message: String) {
        runOnUiThread {
            result.error(ERROR_SAVE_FAILED, message, null)
        }
    }
}
