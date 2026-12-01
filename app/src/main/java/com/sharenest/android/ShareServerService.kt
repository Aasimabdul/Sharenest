package com.sharenest.android

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.IBinder
import androidx.documentfile.provider.DocumentFile
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.net.ServerSocket
import java.net.URLDecoder
import java.nio.charset.StandardCharsets
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

class ShareServerService : Service() {
    private var server: ReadOnlyHttpServer? = null

    override fun onCreate() {
        super.onCreate()
        val manager = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) {
            manager.createNotificationChannel(NotificationChannel(CHANNEL, "ShareNest sharing", NotificationManager.IMPORTANCE_LOW))
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopServer()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        val uri = intent?.getStringExtra(EXTRA_TREE)
        if (uri.isNullOrBlank()) {
            stopSelf()
            return START_NOT_STICKY
        }
        startForeground(NOTIFICATION_ID, notification())
        stopServer()
        server = ReadOnlyHttpServer(Uri.parse(uri), contentResolver).also {
            try { it.start() } catch (_: Exception) {
                sendBroadcast(Intent(ACTION_ERROR).setPackage(packageName))
                stopServer()
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
        }
        return START_NOT_STICKY
    }

    private fun notification(): Notification {
        val builder = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CHANNEL) else Notification.Builder(this)
        return builder.setContentTitle("ShareNest is sharing")
            .setContentText("Read-only HTTP sharing on port 8080")
            .setSmallIcon(android.R.drawable.stat_sys_upload_done)
            .setOngoing(true)
            .addAction(Notification.Action.Builder(null, "Stop", android.app.PendingIntent.getService(
                this, 1, Intent(this, ShareServerService::class.java).setAction(ACTION_STOP),
                android.app.PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 23) android.app.PendingIntent.FLAG_IMMUTABLE else 0
            )).build())
            .build()
    }

    private fun stopServer() { server?.stop(); server = null }
    override fun onDestroy() { stopServer(); super.onDestroy() }
    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        const val ACTION_STOP = "com.sharenest.android.STOP"
        const val ACTION_ERROR = "com.sharenest.android.SERVER_ERROR"
        const val EXTRA_TREE = "tree_uri"
        private const val CHANNEL = "sharenest-server"
        private const val NOTIFICATION_ID = 8080
    }
}

private class ReadOnlyHttpServer(private val treeUri: Uri, private val resolver: android.content.ContentResolver) {
    private val running = AtomicBoolean(false)
    private val workers = Executors.newFixedThreadPool(4)
    @Volatile private var socket: ServerSocket? = null

    fun start() {
        if (!running.compareAndSet(false, true)) return
        val root = DocumentFile.fromTreeUri(resolverContext(), treeUri)
        if (root == null || !root.canRead()) { running.set(false); error("Selected folder is not readable") }
        val bound = ServerSocket(8080, 32, java.net.InetAddress.getByName("0.0.0.0"))
        socket = bound
        workers.execute {
            while (running.get()) {
                try { workers.execute { handle(bound.accept()) } }
                catch (_: Exception) { if (running.get()) running.set(false) }
            }
        }
    }

    // DocumentFile needs only the URI and resolver for traversal; no filesystem path is constructed.
    private fun resolverContext(): android.content.Context = appContext
    private val appContext: android.content.Context get() = contextHolder ?: error("Context unavailable")
    private var contextHolder: android.content.Context? = null

    fun attachContext(context: android.content.Context) { contextHolder = context.applicationContext }

    private fun handle(client: java.net.Socket) {
        client.use { s ->
            s.soTimeout = 15000
            val input = BufferedInputStream(s.getInputStream())
            val output = BufferedOutputStream(s.getOutputStream())
            try {
                val requestLine = readLine(input, 8192) ?: return
                val parts = requestLine.split(' ')
                if (parts.size < 2 || (parts[0] != "GET" && parts[0] != "HEAD")) {
                    respond(output, 405, "Method Not Allowed", "Only GET and HEAD are supported."); return
                }
                var lineCount = 0
                while (true) {
                    val line = readLine(input, 8192) ?: break
                    if (line.isEmpty()) break
                    lineCount += line.length
                    if (lineCount > 16384) { respond(output, 431, "Request Header Fields Too Large", "Headers too large."); return }
                }
                val decoded = try { URLDecoder.decode(parts[1].substringBefore('?').replace("+", "%2B"), "UTF-8") } catch (_: Exception) { respond(output, 400, "Bad Request", "Invalid path."); return }
                val segments = decoded.split('/').filter { it.isNotEmpty() }
                if (segments.any { it == "." || it == ".." || it.contains('\\') || it.indexOf('\u0000') >= 0 }) {
                    respond(output, 403, "Forbidden", "Path is outside the shared folder."); return
                }
                var doc = DocumentFile.fromTreeUri(appContext, treeUri) ?: run { respond(output, 500, "Server Error", "Shared folder unavailable."); return }
                for (segment in segments) {
                    doc = doc.findFile(segment) ?: run { respond(output, 404, "Not Found", "File not found."); return }
                }
                if (doc.isDirectory) {
                    val html = buildString {
                        append("<!doctype html><meta charset=\"utf-8\"><title>ShareNest</title><h1>ShareNest</h1><ul>")
                        if (segments.isNotEmpty()) append("<li><a href=\"../\">..</a></li>")
                        doc.listFiles().sortedBy { it.name?.lowercase() }.forEach { item ->
                            val name = item.name ?: return@forEach
                            val href = name.toByteArray(StandardCharsets.UTF_8).joinToString("") { b -> "%%%02X".format(b.toInt() and 255) }
                            append("<li><a href=\"").append(href).append(if (item.isDirectory) "/" else "").append("\">")
                                .append(escapeHtml(name)).append(if (item.isDirectory) "/" else "").append("</a></li>")
                        }
                        append("</ul><p>Read-only local network sharing.</p>")
                    }.toByteArray(StandardCharsets.UTF_8)
                    output.write("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: ${html.size}\r\nConnection: close\r\n\r\n".toByteArray())
                    if (parts[0] == "GET") output.write(html)
                } else {
                    val length = doc.length().coerceAtLeast(0)
                    val type = doc.type ?: java.net.URLConnection.guessContentTypeFromName(doc.name ?: "") ?: "application/octet-stream"
                    val range = "" // Range support is planned; do not advertise partial responses in this MVP.
                    output.write("HTTP/1.1 200 OK\r\nContent-Type: $type\r\nContent-Length: $length\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n".toByteArray())
                    if (parts[0] == "GET") resolver.openInputStream(doc.uri)?.use { stream ->
                        val buffer = ByteArray(16 * 1024)
                        var remaining = length
                        while (remaining > 0) {
                            val count = stream.read(buffer, 0, minOf(buffer.size.toLong(), remaining).toInt())
                            if (count < 0) break
                            output.write(buffer, 0, count); remaining -= count
                        }
                    }
                }
                output.flush()
            } catch (_: Exception) { /* Client disconnects are expected; never log file contents. */ }
        }
    }

    private fun readLine(input: BufferedInputStream, max: Int): String? {
        val out = java.io.ByteArrayOutputStream()
        while (out.size() < max) {
            val b = input.read()
            if (b < 0) return if (out.size() == 0) null else out.toString("UTF-8")
            if (b == 10) break
            if (b != 13) out.write(b)
        }
        return if (out.size() >= max) null else out.toString("UTF-8")
    }
    private fun respond(out: BufferedOutputStream, code: Int, reason: String, message: String) {
        val body = message.toByteArray(StandardCharsets.UTF_8)
        out.write("HTTP/1.1 $code $reason\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: ${body.size}\r\nConnection: close\r\n\r\n".toByteArray())
        out.write(body); out.flush()
    }
    private fun escapeHtml(s: String) = s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\"", "&quot;")
    fun stop() { running.set(false); try { socket?.close() } catch (_: Exception) {}; socket = null; workers.shutdownNow() }
}
