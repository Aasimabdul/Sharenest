# ShareNest

**Share. Stream. Access.**

ShareNest turns an Android phone into a simple file server for devices on the same local network. Choose a folder, start sharing, and open the address shown in the app from a browser on another device.

## What it does

- Shares one folder selected through Android's Storage Access Framework.
- Serves a read-only directory listing and file downloads over HTTP on port 8080.
- Keeps sharing in a foreground service with a persistent notification and a Stop action.
- Works over your local network without an account, cloud service, API key, or required internet connection.
- Supports Android 8.0 (API 26) and later.

## Use it

1. Install and open ShareNest.
2. Tap **Choose folder** and grant access to the folder you want to share.
3. Connect both devices to the same local Wi-Fi network.
4. Tap **Start sharing**. Allow notifications so Android can show the ongoing sharing notification.
5. On the other device, open the HTTP address displayed in ShareNest (port 8080).
6. Tap **Stop sharing** in the app or use Stop in the notification when finished.

If the app shows `your-device-ip`, check that Wi-Fi is connected and retry. Some guest Wi-Fi networks isolate devices and prevent local sharing.

## Build

Requirements: JDK 17, Android SDK 35, and Gradle 8.11.1.

```sh
gradle --no-daemon :app:assembleDebug :app:testDebugUnitTest
```

The debug APK is written to `app/build/outputs/apk/debug/app-debug.apk`. GitHub Actions runs the same build and unit-test tasks for pushes to `main` and `feat/android-mvp`, and for pull requests targeting `main`. It uploads the debug APK as the `sharenest-debug-apk` workflow artifact.

## Privacy and security

ShareNest does not upload files to a server. The HTTP server is read-only: it accepts GET and HEAD requests and does not support uploads or remote file changes. Only the folder chosen in the app is exposed.

HTTP traffic on a local network is not encrypted and this MVP does not require a visitor password. Share only on a network you trust, and stop the server when you are done. Avoid public or untrusted Wi-Fi.

## Current scope

The current MVP implements local HTTP folder browsing and file downloads. WebDAV, SMB, folder synchronization, cloud access, and authenticated sharing are not implemented.

## Project

- **Application ID:** `com.sharenest.android`
- **Language and UI:** Kotlin and Jetpack Compose with Material 3
- **Folder access:** Android Storage Access Framework
- **Server lifecycle:** Android foreground service
- **License:** MIT (see [LICENSE](LICENSE))
