package com.gannet.downloader

import android.os.Handler
import android.os.Looper

object DownloadActionBus {
    private const val MAX_PENDING_ACTIONS = 10

    private data class ActionEvent(
        val action: String,
        val downloadId: String?,
    )

    private val lock = Any()
    private val mainHandler = Handler(Looper.getMainLooper())
    private val pending = ArrayDeque<ActionEvent>()
    private var listener: ((String, String?) -> Unit)? = null

    fun post(action: String, downloadId: String?) {
        val dispatch = Runnable {
            val activeListener: ((String, String?) -> Unit)?
            synchronized(lock) {
                activeListener = listener
                if (activeListener == null) {
                    if (pending.size >= MAX_PENDING_ACTIONS) {
                        pending.removeFirst()
                    }
                    pending.addLast(ActionEvent(action, downloadId))
                }
            }
            activeListener?.invoke(action, downloadId)
        }
        if (Looper.myLooper() == Looper.getMainLooper()) {
            dispatch.run()
        } else {
            mainHandler.post(dispatch)
        }
    }

    fun registerListener(newListener: (String, String?) -> Unit) {
        val toDrain: List<ActionEvent>
        synchronized(lock) {
            listener = newListener
            toDrain = pending.toList()
            pending.clear()
        }
        val deliver = {
            for (event in toDrain) {
                newListener(event.action, event.downloadId)
            }
        }
        if (Looper.myLooper() == Looper.getMainLooper()) {
            deliver()
        } else {
            mainHandler.post(deliver)
        }
    }

    fun unregisterListener(target: ((String, String?) -> Unit)? = null) {
        synchronized(lock) {
            if (target == null || listener === target) {
                listener = null
            }
        }
    }
}
