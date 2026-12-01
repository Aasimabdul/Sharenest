# ShareNest

**Share. Stream. Access.**

ShareNest turns an Android phone into a local network file server. It now includes a .NET for Android SMB2/SMB3 server on port **4450**, with a foreground service, a configurable account, and a LAN address helper.

## Current ShareNest app

- SMB2/SMB3 server based on SMBLibrary, using the non-privileged port 4450.
- Username and password settings, with account authentication.
- Start and stop controls and a persistent Android notification.
- LAN address display and connection helpers.
- No cloud account or external server is needed.

The SMB service currently follows the upstream Android server's storage model and requires Android **All files access**. SMB clients can read and write files in shared device storage. Only use it on a trusted local network, set a strong password, and stop sharing when finished.

## Build

The ShareNest Android app is in `dotnet/src/ShareNest`. It targets .NET 10 for Android and depends on the pinned SMBLibrary source submodule at `dotnet/SMBLibrary`.

GitHub Actions builds a debug APK and runs the existing Kotlin unit tests. The APK is uploaded as the `sharenest-debug-apk` workflow artifact.

## Protocol status

SMB2/SMB3 is implemented in the .NET app. The existing Kotlin HTTP server remains read-only in the legacy module, but it is not currently packaged as part of the .NET app. FTP and UPnP/DLNA are not implemented yet and are not presented as working services.

## Project identity

- App name: ShareNest
- Application ID: `com.sharenest.android`
- SMB port: 4450 (clients may need to enter the port manually)
- Kotlin Compose code is retained under `app/` as the earlier implementation.
- .NET Android SMB app source is under `dotnet/src/ShareNest/`

## Licensing

ShareNest UI and app code retain the upstream Apache-2.0 license notice. SMBLibrary is a pinned external source dependency under LGPL-3.0-or-later; see `dotnet/src/ShareNest/NOTICE` and the submodule license.
