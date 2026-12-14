# ShareNest

**Share. Stream. Access.**

ShareNest turns an Android phone into a local network file server. It works without a cloud account or external server. The home screen shows the phone's current LAN address, real service status, and separate controls for SMB/Samba, FTP, UPnP/DLNA, and HTTP.

## Sharing services

- **SMB/Samba** on port **4450**, with a username and password. Some computers require the port to be entered manually.
- **FTP** on port **2121**, using the configured ShareNest username and password. FTP is unencrypted unless the client negotiates explicit FTPS; a client may ask you to trust the local certificate.
- **UPnP/DLNA** is discoverable by compatible TVs and players on the same local network. Discovery uses UDP port 1900; media browsing and streaming use HTTP port 8200.
- **HTTP file browser** on port **8080** lists and downloads files from the shared folder. It is read-only and does not accept uploads.
- A persistent Android notification stays visible while a sharing service is running.

SMB 2/3 and FTP can change files in the shared folder. UPnP/DLNA and HTTP only browse or stream. ShareNest requires Android **All files access** to serve files from the selected folder. On Android 17 with an app target of API 37 or higher, also grant Android's **Local network** permission when prompted.

## Use it

1. Open ShareNest and grant **All files access** when Android asks.
2. On the home screen, switch on the services you need. Each switch can be turned off separately.
3. Tap the gear, choose **Shared folder**, and select a folder from internal storage. ShareNest starts by sharing internal storage; the selected folder is saved for later.
4. Keep the phone and the other device on the same Wi-Fi network, or use **ShareNest hotspot** on the home screen to open Android hotspot settings and enable tethering there. Android retains control of hotspot activation, name, password, and security. Connect the computer to that hotspot, return to ShareNest, then use the IPv4 address shown on the home screen and the port shown under each running service.
5. In Settings, set the username and password for SMB/FTP, change the in-app name, or switch the theme.
6. Turn services off when finished.

The folder picker supports internal shared storage. Removable SD card folders are not available to the current path-based server.

## Windows and Linux builds

GitHub Actions also publishes self-contained **Windows x64** and **Linux x64** desktop hosts. Download the matching artifact, extract it, and run `ShareNest.Desktop.exe --help` on Windows or `chmod +x ShareNest.Desktop && ./ShareNest.Desktop --help` on Linux. By default the host starts SMB, FTP, UPnP/DLNA, and read-only HTTP from `ShareNestShare` in the current user's home folder. Use `--root` to choose another folder and `--no-smb`, `--no-ftp`, `--no-upnp`, or `--no-http` to turn off individual services. It prints a randomly generated FTP/SMB password at startup unless `--password` is supplied.

The desktop package is a console host; the Android app remains the touch interface.

## Network notes

- The home screen searches the phone's active LAN and hotspot interfaces for a usable IPv4 address. The address clears when no usable local network is available.
- A hotspot or router can block traffic between devices. Guest-network isolation can prevent connections, and some hotspots block UPnP multicast discovery.
- Keep SMB and FTP credentials private. HTTP and DLNA streams are not password-protected.

## Build

The .NET Android app is in `dotnet/src/ShareNest`; the earlier Kotlin app remains under `app/`. The debug APK targets **arm64-v8a** to keep the download small; older 32-bit-only phones are not included.

GitHub Actions builds the APK, runs LAN-address validation, FTP authentication/download and read-only HTTP smoke tests plus retained Kotlin build/unit tests, uploads the debug APK as `sharenest-debug-apk`, and reports its size against the 20 MiB target.
