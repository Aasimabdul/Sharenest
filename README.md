# ShareNest

**Share. Stream. Access.**

ShareNest turns an Android phone into a local network file server. No cloud account or external server is required. The home screen keeps sharing controls simple: turn SMB/Samba, FTP, UPnP/DLNA, and HTTP on or off independently, see each service's live status, and check the phone's LAN IP.

## Sharing services

- **SMB/Samba** on port **4450**, with a username and password. Some computers require the port to be entered manually.
- **FTP** on port **2121**, using the configured ShareNest username and password. FTP is unencrypted unless the client negotiates explicit FTPS; the local certificate may require trust.
- **UPnP/DLNA** is discovered by compatible TVs and players on the same Wi-Fi. SSDP discovery uses UDP port 1900 and media streams use HTTP port 8200. It shares common audio, video, and image formats without transcoding.
- **HTTP file browser** on port **8080** lists and downloads files from shared storage. It is read-only and does not accept uploads.
- A persistent Android foreground notification stays active while any sharing service is running.

SMB and FTP can create or change files in shared device storage. UPnP/DLNA and HTTP only browse or stream files. The app requires Android **All files access** to share the current storage root. Use a trusted local network and a strong password.

## Use it

1. Open ShareNest and turn on any of the four service switches.
2. Grant **All files access** when Android asks.
3. Use the LAN IP and running status shown on the home screen to connect from another device.
4. Tap the gear to set the FTP/SMB username and password, change the name shown inside the app, or switch between light and dark themes.
5. Turn each service off when finished.

The app-name setting changes the name shown in ShareNest. The Android launcher label remains **ShareNest**.

## Build

The .NET Android app is in `dotnet/src/ShareNest`; the earlier Kotlin app remains under `app/`. The debug APK build targets **arm64-v8a** to reduce download and install size. It does not include 32-bit or x86 Android builds.

GitHub Actions builds the APK, runs FTP authentication and read-only HTTP smoke tests plus the retained Kotlin build/unit tests, uploads the APK as `sharenest-debug-apk`, and reports its size against the 20 MiB target.

## Network and security notes

- FTP is plaintext unless explicit FTPS is negotiated.
- HTTP and UPnP media streams are unauthenticated and read-only on the local network.
- SMB and FTP use the configured account and support writes.
- Guest Wi-Fi can block device-to-device traffic or multicast discovery. UPnP/DLNA discovery may be unavailable on such networks.
- The app opts out of Android backup for app-private settings.

## Project identity

- App name: ShareNest
- Application ID: `com.sharenest.android`
- Minimum Android version: 6.0 (API 23)
- SMB port: 4450
- FTP port: 2121
- UPnP/DLNA: UDP 1900 and HTTP 8200
- HTTP file browser: port 8080

## Licensing

ShareNest app code retains the Apache-2.0 notice. SMBLibrary is a pinned source dependency under LGPL-3.0-or-later; see `dotnet/src/ShareNest/NOTICE` and `dotnet/SMBLibrary`. FubarDev.FtpServer is distributed under its package license.
