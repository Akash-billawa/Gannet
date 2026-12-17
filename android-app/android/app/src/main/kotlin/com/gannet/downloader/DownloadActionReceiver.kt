package com.gannet.downloader

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

class DownloadActionReceiver : BroadcastReceiver() {
    companion object {
        const val ACTION_DOWNLOAD_CONTROL = "com.gannet.downloader.ACTION_DOWNLOAD_CONTROL"
        const val EXTRA_ACTION = "extra_action"
        const val EXTRA_ID = "extra_id"
    }

    override fun onReceive(context: Context?, intent: Intent?) {
        val action = intent?.getStringExtra(EXTRA_ACTION)?.takeIf { it.isNotBlank() } ?: return
        val id = intent.getStringExtra(EXTRA_ID)?.takeIf { it.isNotBlank() }
        DownloadActionBus.post(action, id)
    }
}
