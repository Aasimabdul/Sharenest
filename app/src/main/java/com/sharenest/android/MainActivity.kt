package com.sharenest.android

import android.Manifest
import android.content.BroadcastReceiver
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
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.documentfile.provider.DocumentFile

class MainActivity : ComponentActivity() {
    private var tree by mutableStateOf<Uri?>(null)
    private var sharing by mutableStateOf(false)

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
        setContent {
            MaterialTheme {
                Surface(Modifier.fillMaxSize()) {
                    ShareScreen(
                        tree = tree,
                        sharing = sharing,
                        choose = { picker.launch(tree) },
                        start = { requestNotificationAndStart() },
                        stop = {
                            startService(Intent(this, ShareServerService::class.java).setAction(ShareServerService.ACTION_STOP))
                        }
                    )
                }
            }
        }
    }

    override fun onStart() {
        super.onStart()
        val filter = IntentFilter(ShareServerService.ACTION_STATUS)
        ContextCompat.registerReceiver(this, serviceReceiver, filter, ContextCompat.RECEIVER_NOT_EXPORTED)
        sharing = getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean(KEY_SHARING, false)
    }

    override fun onStop() {
        unregisterReceiver(serviceReceiver)
        super.onStop()
    }

    private fun requestNotificationAndStart() {
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        } else {
            startServer()
        }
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
    }
}

@Composable
private fun ShareScreen(tree: Uri?, sharing: Boolean, choose: () -> Unit, start: () -> Unit, stop: () -> Unit) {
    val context = LocalContext.current
    val folder = remember(tree) { tree?.let { DocumentFile.fromTreeUri(context, it)?.name } ?: "No folder selected" }
    val ip = remember { localAddress(context) }
    val address = if (ip == "your-device-ip") ip else "http://$ip:8080"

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
                if (sharing) SelectionContainer { Text(address, style = MaterialTheme.typography.titleMedium) }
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
    val ip = wifi?.connectionInfo?.ipAddress ?: 0
    return if (ip == 0) "your-device-ip" else
        listOf(ip and 255, ip shr 8 and 255, ip shr 16 and 255, ip shr 24 and 255).joinToString(".")
}
