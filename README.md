# ShareNest

**Share. Stream. Access.**

ShareNest turns an Android phone into a local network file server. It works without a cloud account or external server. Enable the services you want and use the addresses shown in the app.

## Sharing services

- **SMB2/SMB3** on port **4450**, with a username and password. Some computers require the port to be entered manually.
- **FTP** on port **2121**, using the configured ShareNest username and password. FTP transfers are not encrypted by default; use trusted Wi-Fi only. The service has explicit FTPS support for clients that request TLS, using a locally generated certificate that clients may ask you to trust.
- **UPnP/DLNA media server**, discovered by compatible TVs and players on the same Wi-Fi. SSDP discovery uses UDP port 1900 and media streams use HTTP port 8200. It shares common audio, video, and image formats without transcoding.
- **Dark mode**, with a saved in-app switch.
- A persistent Android foreground service keeps sharing active while ShareNest is in the background.

SMB and FTP can create or change files in shared device storage. UPnP/DLNA is for browsing and streaming media. The app requires Android **All files access** for the current storage backend. Share only on a network you trust, use a strong password, and stop sharing when finished.

## Use it

1. Install and open ShareNest.
2. Grant **All files access** when Android asks.
3. Set a non-empty username and strong password, then tap **Apply Settings**.
4. Connect the phone and client device to the same Wi-Fi network.
5. Tap **Start**. Enable FTP and/or UPnP/DLNA from the settings if you want them.
6. Use the SMB/FTP addresses displayed in the app. For DLNA, refresh the media-server list on your TV or player and select **ShareNest**.
7. Tap **Stop** when finished.

FTP uses the same credentials as SMB to keep account management in one place. If a client does not support explicit FTPS, its FTP login and file transfers are sent without encryption.

## Build

The packaged Android app is in `dotnet/src/ShareNest`. It targets .NET 10 for Android and uses the pinned SMBLibrary source submodule at `dotnet/SMBLibrary`; FTP uses FubarDev.FtpServer.

GitHub Actions builds the .NET debug APK, runs the retained Kotlin module's build and unit tests, and uploads the APK as `sharenest-debug-apk`.

## Protocol notes

UPnP/DLNA exposes media files under shared device storage. It supports media browsing and byte-range HTTP streaming, with no transcoding or remote write operations. FTP and SMB are writable to match the chosen server behavior.

Some Wi-Fi networks block device-to-device traffic or multicast discovery. In that case SMB/FTP may still work by IP address, while UPnP/DLNA discovery may not.

## Project identity

- App name: ShareNest
- Application ID: `com.sharenest.android`
- Minimum Android version: 6.0 (API 23)
- SMB port: 4450
- FTP port: 2121
- UPnP/DLNA media HTTP port: 8200

The earlier Kotlin/Compose implementation is retained under `app/` and continues to build in CI.

## Licensing

ShareNest app code retains the Apache-2.0 notice. SMBLibrary is a pinned source dependency under LGPL-3.0-or-later; see `dotnet/src/ShareNest/NOTICE` and `dotnet/SMBLibrary`. FubarDev.FtpServer is distributed under its package license.
