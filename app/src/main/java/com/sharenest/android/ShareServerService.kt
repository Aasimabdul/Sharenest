package com.sharenest.android

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ContentResolver
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.IBinder
import androidx.documentfile.provider.DocumentFile
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.ByteArrayOutputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.URLConnection
import java.net.URLDecoder
import java.nio.charset.StandardCharsets
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

class ShareServerService : Service() {
    @Volatile private var server: ReadOnlyHttpServer? = null

    override fun onCreate() {
        super.onCreate()
        if (Build.VERSION.SDK_INT >= 26) {
            getSystemService(NotificationManager::class.java).createNotificationChannel(
                NotificationChannel(CHANNEL, "ShareNest sharing", NotificationManager.IMPORTANCE_LOW)
            )
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopSharing()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        val uri = intent?.getStringExtra(EXTRA_TREE)?.let(Uri::parse)
        if (uri == null) {
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        startForeground(NOTIFICATION_ID, notification())
        stopSharing()
        val next = ReadOnlyHttpServer(applicationContext, uri, contentResolver)
        server = next
        try {
            next.start()
            updateSharingState(true)
        } catch (_: Exception) {
            stopSharing()
            stopForeground(STOP_FOREGROUND_REMOVE)
            sendBroadcast(Intent(ACTION_ERROR).setPackage(packageName))
            stopSelf(startId)
        }
        return START_NOT_STICKY
    }

    private fun stopSharing() {
        server?.stop()
        server = null
        updateSharingState(false)
    }

    private fun updateSharingState(isSharing: Boolean) {
        getSharedPreferences(PREFS, MODE_PRIVATE).edit().putBoolean(KEY_SHARING, isSharing).apply()
        sendBroadcast(Intent(ACTION_STATUS).setPackage(packageName).putExtra(EXTRA_SHARING, isSharing))
    }

    private fun notification(): Notification {
        val stopIntent = PendingIntent.getService(
            this, 1, Intent(this, ShareServerService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 23) PendingIntent.FLAG_IMMUTABLE else 0
        )
        val builder = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CHANNEL) else Notification.Builder(this)
        return builder.setContentTitle("ShareNest is sharing")
            .setContentText("Read-only HTTP sharing on port 8080")
            .setSmallIcon(android.R.drawable.stat_sys_upload_done)
            .setOngoing(true)
            .addAction(Notification.Action.Builder(null, "Stop", stopIntent).build())
            .build()
    }

    override fun onDestroy() {
        stopSharing()
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        const val ACTION_STOP = "com.sharenest.android.STOP"
        const val ACTION_ERROR = "com.sharenest.android.SERVER_ERROR"
        const val ACTION_STATUS = "com.sharenest.android.SERVER_STATUS"
        const val EXTRA_SHARING = "sharing"
        const val EXTRA_TREE = "tree_uri"
        private const val CHANNEL = "sharenest-server"
        private const val NOTIFICATION_ID = 8080
        private const val PREFS = "sharenest"
        private const val KEY_SHARING = "sharing"
    }
}

private class ReadOnlyHttpServer(
    private val context: android.content.Context,
    private val treeUri: Uri,
    private val resolver: ContentResolver
) {
    private val running = AtomicBoolean(false)
    private val acceptor: ExecutorService = Executors.newSingleThreadExecutor()
    private val workers: ExecutorService = Executors.newFixedThreadPool(4)
    @Volatile private var socket: ServerSocket? = null

    fun start() {
        if (!running.compareAndSet(false, true)) return
        val root = DocumentFile.fromTreeUri(context, treeUri)
        if (root == null || !root.canRead()) {
            running.set(false)
            throw IllegalStateException("Selected folder is not readable")
        }
        val bound = ServerSocket(PORT, 32, InetAddress.getByName("0.0.0.0"))
        socket = bound
        acceptor.execute {
            while (running.get()) {
                try {
                    val client = bound.accept()
                    workers.execute { handle(client) }
                } catch (_: Exception) {
                    if (running.get()) running.set(false)
                }
            }
        }
    }

    private fun handle(client: java.net.Socket) {
        client.use { connection ->
            connection.soTimeout = 15_000
            val input = BufferedInputStream(connection.getInputStream())
            val output = BufferedOutputStream(connection.getOutputStream())
            try {
                val requestLine = readLine(input, 8192) ?: return
                val parts = requestLine.split(' ')
                if (parts.size != 3 || (parts[0] != "GET" && parts[0] != "HEAD") || !parts[2].startsWith("HTTP/1.")) {
                    respond(output, 400, "Bad Request", "Invalid request.")
                    return
                }
                var headersSize = 0
                while (true) {
                    val line = readLine(input, 8192) ?: run { respond(output, 400, "Bad Request", "Invalid headers."); return }
                    if (line.isEmpty()) break
                    headersSize += line.length
                    if (headersSize > 16_384) { respond(output, 431, "Request Header Fields Too Large", "Headers too large."); return }
                }
                val path = try {
                    URLDecoder.decode(parts[1].substringBefore('?').replace("+", "%2B"), "UTF-8")
                } catch (_: Exception) {
                    respond(output, 400, "Bad Request", "Invalid path.")
                    return
                }
                val segments = path.split('/').filter { it.isNotEmpty() }
                if (segments.any { it == "." || it == ".." || it.contains('\\') || it.contains('\u0000') }) {
                    respond(output, 403, "Forbidden", "Path is outside the shared folder.")
                    return
                }
                var document = DocumentFile.fromTreeUri(context, treeUri)
                    ?: run { respond(output, 500, "Server Error", "Shared folder unavailable."); return }
                for (segment in segments) {
                    document = document.findFile(segment)
                        ?: run { respond(output, 404, "Not Found", "File not found."); return }
                }
                if (!document.canRead()) {
                    respond(output, 403, "Forbidden", "This item cannot be read.")
                    return
                }
                if (document.isDirectory) {
                    val body = directoryPage(document, segments.isNotEmpty())
                    writeHeaders(output, 200, "OK", "text/html; charset=utf-8", body.size.toLong())
                    if (parts[0] == "GET") output.write(body)
                } else {
                    val bodyLength = document.length().coerceAtLeast(0)
                    val name = document.name.orEmpty().replace("\r", "").replace("\n", "")
                    val mime = (document.type ?: URLConnection.guessContentTypeFromName(name) ?: "application/octet-stream")
                        .replace("\r", "").replace("\n", "")
                    writeHeaders(output, 200, "OK", mime, bodyLength)
                    if (parts[0] == "GET") {
                        val stream = resolver.openInputStream(document.uri)
                            ?: run { respond(output, 404, "Not Found", "File is unavailable."); return }
                        stream.use { source ->
                            val buffer = ByteArray(16 * 1024)
                            var remaining = bodyLength
                            while (remaining > 0) {
                                val count = source.read(buffer, 0, minOf(buffer.size.toLong(), remaining).toInt())
                                if (count < 0) break
                                output.write(buffer, 0, count)
                                remaining -= count
                            }
                        }
                    }
                }
                output.flush()
            } catch (_: Exception) {
                // Client disconnects are expected. File contents and paths are never logged.
            }
        }
    }

    private fun directoryPage(directory: DocumentFile, hasParent: Boolean): ByteArray {
        val html = buildString {
            append("<!doctype html><html><head><meta charset=\"utf-8\"><title>ShareNest</title></head><body><h1>ShareNest</h1><ul>")
            if (hasParent) append("<li><a href=\"../\">..</a></li>")
            directory.listFiles().filter { it.canRead() }.sortedBy { it.name?.lowercase() }.forEach { child ->
                val name = child.name ?: return@forEach
                val href = encodePathSegment(name)
                append("<li><a href=\"").append(href).append(if (child.isDirectory) "/" else "").append("\">")
                    .append(escapeHtml(name)).append(if (child.isDirectory) "/" else "").append("</a></li>")
            }
            append("</ul><p>Read-only local network sharing.</p></body></html>")
        }
        return html.toByteArray(StandardCharsets.UTF_8)
    }

    private fun encodePathSegment(value: String): String = value.toByteArray(StandardCharsets.UTF_8)
        .joinToString("") { byte ->
            val valueByte = byte.toInt() and 0xff
            if ((valueByte in 0x41..0x5a) || (valueByte in 0x61..0x7a) || (valueByte in 0x30..0x39) || valueByte in listOf(0x2d, 0x2e, 0x5f, 0x7e)) {
                valueByte.toChar().toString()
            } else "%%%02X".format(valueByte)
        }

    private fun escapeHtml(value: String): String = value.replace("&", "&amp;").replace("<", "&lt;")
        .replace(">", "&gt;").replace("\"", "&quot;").replace("'", "&#39;")

    private fun writeHeaders(out: BufferedOutputStream, code: Int, reason: String, contentType: String, length: Long) {
        out.write("HTTP/1.1 $code $reason\r\nContent-Type: $contentType\r\nContent-Length: $length\r\nConnection: close\r\n\r\n".toByteArray(StandardCharsets.US_ASCII))
    }

    private fun respond(out: BufferedOutputStream, code: Int, reason: String, message: String) {
        val body = message.toByteArray(StandardCharsets.UTF_8)
        writeHeaders(out, code, reason, "text/plain; charset=utf-8", body.size.toLong())
        out.write(body)
        out.flush()
    }

    private fun readLine(input: BufferedInputStream, max: Int): String? {
        val line = ByteArrayOutputStream()
        while (line.size() < max) {
            val value = input.read()
            if (value < 0) return if (line.size() == 0) null else line.toString("UTF-8")
            if (value == 10) return line.toString("UTF-8")
            if (value != 13) line.write(value)
        }
        return null
    }

    fun stop() {
        if (!running.getAndSet(false)) return
        try { socket?.close() } catch (_: Exception) { }
        socket = null
        acceptor.shutdownNow()
        workers.shutdownNow()
    }

    companion object {
        private const val PORT = 8080
    }
}
