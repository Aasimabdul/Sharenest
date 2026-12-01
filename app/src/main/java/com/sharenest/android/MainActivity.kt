package com.sharenest.android

import android.Manifest
import android.content.BroadcastReceiver
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.net.Uri
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.documentfile.provider.DocumentFile

class MainActivity : ComponentActivity() {
    private var tree by mutableStateOf<Uri?>(null)
    private var sharing by mutableStateOf(false)
    private var darkMode by mutableStateOf(false)
    private var ipAddress by mutableStateOf("Checking…")

    private val picker = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri ->
        if (uri != null) try {
            contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
            tree = uri
            getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(KEY_TREE, uri.toString()).apply()
        } catch (_: SecurityException) {
            Toast.makeText(this, "Could not save folder access. Choose the folder again.", Toast.LENGTH_LONG).show()
        }
    }

    private val notificationPermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) {
        startServer()
    }

    private val serviceReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            sharing = intent.getBooleanExtra(ShareServerService.EXTRA_SHARING, false)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val preferences = getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        tree = preferences.getString(KEY_TREE, null)?.let(Uri::parse)
        sharing = preferences.getBoolean(KEY_SHARING, false)
        darkMode = preferences.getBoolean(KEY_DARK_MODE, false)
        ipAddress = localAddress(this)
        setContent {
            val scheme = if (darkMode) darkColorScheme(primary = Color(0xFF83DDB9), secondary = Color(0xFFB5C9FF))
                else lightColorScheme(primary = Color(0xFF176B52), secondary = Color(0xFF405D92))
            MaterialTheme(colorScheme = scheme) {
                Surface(Modifier.fillMaxSize()) {
                    ShareScreen(
                        tree = tree,
                        sharing = sharing,
                        darkMode = darkMode,
                        ipAddress = ipAddress,
                        onDarkModeChanged = { enabled ->
                            darkMode = enabled
                            preferences.edit().putBoolean(KEY_DARK_MODE, enabled).apply()
                        },
                        choose = { picker.launch(tree) },
                        start = { requestNotificationAndStart() },
                        stop = { startService(Intent(this, ShareServerService::class.java).setAction(ShareServerService.ACTION_STOP)) },
                        copyIp = {
                            val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                            clipboard.setPrimaryClip(ClipData.newPlainText("ShareNest IP address", ipAddress))
                            Toast.makeText(this, "IP address copied", Toast.LENGTH_SHORT).show()
                        }
                    )
                }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        ipAddress = localAddress(this)
    }

    override fun onStart() {
        super.onStart()
        ContextCompat.registerReceiver(this, serviceReceiver, IntentFilter(ShareServerService.ACTION_STATUS), ContextCompat.RECEIVER_NOT_EXPORTED)
        val preferences = getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        sharing = preferences.getBoolean(KEY_SHARING, false)
        darkMode = preferences.getBoolean(KEY_DARK_MODE, false)
    }

    override fun onStop() {
        unregisterReceiver(serviceReceiver)
        super.onStop()
    }

    private fun requestNotificationAndStart() {
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS) else startServer()
    }

    private fun startServer() {
        val selected = tree ?: return
        try {
            ContextCompat.startForegroundService(
                this,
                Intent(this, ShareServerService::class.java).putExtra(ShareServerService.EXTRA_TREE, selected.toString())
            )
        } catch (_: Exception) {
            Toast.makeText(this, "Sharing could not be started. Check folder access and try again.", Toast.LENGTH_LONG).show()
        }
    }

    companion object {
        private const val PREFS = "sharenest"
        private const val KEY_TREE = "tree"
        private const val KEY_SHARING = "sharing"
        private const val KEY_DARK_MODE = "dark_mode"
    }
}

@Composable
private fun ShareScreen(
    tree: Uri?,
    sharing: Boolean,
    darkMode: Boolean,
    ipAddress: String,
    onDarkModeChanged: (Boolean) -> Unit,
    choose: () -> Unit,
    start: () -> Unit,
    stop: () -> Unit,
    copyIp: () -> Unit
) {
    val context = LocalContext.current
    val folder = remember(tree) { tree?.let { DocumentFile.fromTreeUri(context, it)?.name } ?: "No folder selected" }
    val shareAddress = if (ipAddress == "Not connected") "Not connected to Wi-Fi" else "http://$ipAddress:8080"

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp)
    ) {
        Text("ShareNest", style = MaterialTheme.typography.headlineLarge)
        Text("Share. Stream. Access.", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)

        Card(
            Modifier.fillMaxWidth(),
            colors = CardDefaults.cardColors(
                containerColor = if (sharing) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceVariant
            )
        ) {
            Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(if (sharing) "Sharing is on" else "Ready to share", style = MaterialTheme.typography.titleLarge)
                Text(if (sharing) "Open this address on a device using the same Wi-Fi:" else "Your files stay on this device and are shared only while the server is running.")
                Text("Device IP: $ipAddress", style = MaterialTheme.typography.bodyLarge)
                if (sharing) SelectionContainer { Text(shareAddress, style = MaterialTheme.typography.titleMedium) }
                TextButton(onClick = copyIp, enabled = ipAddress != "Not connected") { Text("Copy IP address") }
            }
        }

        Card(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Shared folder", style = MaterialTheme.typography.titleMedium)
                Text(folder)
                OutlinedButton(onClick = choose, enabled = !sharing) {
                    Text(if (tree == null) "Choose folder" else "Change folder")
                }
            }
        }

        if (sharing) Button(onClick = stop) { Text("Stop sharing") }
        else Button(onClick = start, enabled = tree != null) { Text("Start sharing") }

        Card(Modifier.fillMaxWidth()) {
            Row(
                Modifier.fillMaxWidth().padding(horizontal = 20.dp, vertical = 12.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(Modifier.weight(1f)) {
                    Text("Dark mode", style = MaterialTheme.typography.titleMedium)
                    Text("Use a darker ShareNest appearance", style = MaterialTheme.typography.bodySmall)
                }
                Switch(checked = darkMode, onCheckedChange = onDarkModeChanged)
            }
        }

        Text(
            "Read-only access: visitors can browse and download items in this folder. Uploads and remote changes are disabled.",
            style = MaterialTheme.typography.bodyMedium
        )
        Text(
            "Share only on a trusted local network. HTTP is not encrypted and this version does not use a password.",
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant
        )
    }
}

private fun localAddress(context: Context): String {
    val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
    val address = wifi?.connectionInfo?.ipAddress ?: 0
    if (address == 0) return "Not connected"
    return listOf(address and 255, address shr 8 and 255, address shr 16 and 255, address shr 24 and 255).joinToString(".")
}
