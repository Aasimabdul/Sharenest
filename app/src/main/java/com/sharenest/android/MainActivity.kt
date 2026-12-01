package com.sharenest.android

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.net.wifi.WifiManager
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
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
            getSharedPreferences("sharenest", Context.MODE_PRIVATE).edit().putString("tree", uri.toString()).apply()
        } catch (_: SecurityException) {
            Toast.makeText(this, "Could not save folder access. Choose the folder again.", Toast.LENGTH_LONG).show()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        tree = getSharedPreferences("sharenest", Context.MODE_PRIVATE).getString("tree", null)?.let(Uri::parse)
        setContent {
            MaterialTheme {
                Surface(Modifier.fillMaxSize()) {
                    ShareScreen(tree, sharing,
                        choose = { picker.launch(tree) },
                        start = {
                            val selected = tree
                            if (selected == null) Toast.makeText(this, "Choose a folder first.", Toast.LENGTH_SHORT).show()
                            else try {
                                ContextCompat.startForegroundService(this,
                                    Intent(this, ShareServerService::class.java).putExtra(ShareServerService.EXTRA_TREE, selected.toString()))
                                sharing = true
                            } catch (_: Exception) { Toast.makeText(this, "Sharing could not be started.", Toast.LENGTH_LONG).show() }
                        },
                        stop = {
                            startService(Intent(this, ShareServerService::class.java).setAction(ShareServerService.ACTION_STOP))
                            sharing = false
                        })
                }
            }
        }
    }
}

@Composable
private fun ShareScreen(tree: Uri?, sharing: Boolean, choose: () -> Unit, start: () -> Unit, stop: () -> Unit) {
    val context = LocalContext.current
    val folder = remember(tree) { tree?.let { DocumentFile.fromTreeUri(context, it)?.name } ?: "No folder selected" }
    val ip = remember { getLocalAddress(context) }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(24.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
        Text("ShareNest", style = MaterialTheme.typography.headlineLarge)
        Text("Share. Stream. Access.", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
        Card(Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer)) {
            Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(if (sharing) "Sharing is on" else "Sharing is off", style = MaterialTheme.typography.titleLarge)
                Text("Read-only HTTP sharing on your local Wi-Fi network.")
                if (sharing) Text("Open in a browser: http://$ip:8080")
            }
        }
        Card(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Shared folder", style = MaterialTheme.typography.titleMedium)
                Text(folder)
                OutlinedButton(onClick = choose) { Text(if (tree == null) "Choose folder" else "Change folder") }
            }
        }
        if (sharing) Button(onClick = stop) { Text("Stop sharing") }
        else Button(onClick = start, enabled = tree != null) { Text("Start sharing") }
        Text("Visitors can browse and download items in this folder. Uploads and folder changes are disabled.")
    }
}

private fun getLocalAddress(context: Context): String {
    val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
    val ip = wifi?.connectionInfo?.ipAddress ?: 0
    return if (ip == 0) "your-device-ip" else
        listOf(ip and 255, ip shr 8 and 255, ip shr 16 and 255, ip shr 24 and 255).joinToString(".")
}
