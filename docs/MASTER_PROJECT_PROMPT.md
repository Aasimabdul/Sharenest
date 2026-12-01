# ShareNest — Master Project Prompt

**App name:** ShareNest  
**Tagline:** Share. Stream. Access.  
**Package:** `com.sharenest.android`  
**Repository:** https://github.com/Aasimabdul/Sharenest

## Mission

Act as a senior Android developer, UI/UX designer, network engineer, security engineer, and QA automation engineer. Build a production-quality, lightweight, secure, offline-first Android app that turns a phone into a local-network file-sharing server. Users must be able to start/stop sharing, select authorized folders, enable protocols independently, stream media, browse files from other devices, and control access.

The app must work without cloud accounts, subscriptions, external servers, mandatory API keys, or internet access. Do not ship a static prototype, simulated server, fake status, placeholder controls, or nonfunctional protocol switches.

## 1. Technology

- Android; Kotlin; Jetpack Compose and Material 3.
- MVVM / clean separation of UI, domain, and networking.
- Kotlin Coroutines and Flow; DataStore; Android Storage Access Framework (SAF).
- Foreground service with persistent notification when required for active server operation.
- JUnit, coroutine tests, Compose UI tests, and instrumentation tests.
- Gradle version catalog; minimal maintained dependencies; manual dependency injection unless a framework clearly helps.
- Minimum Android 8.0 (API 26), unless a documented technical constraint requires otherwise. Use the latest stable target SDK supported by the build environment.

## 2. Dashboard and server lifecycle

Build a polished dashboard based on the supplied ShareNest concept and icon: logo/name, tagline, prominent master ON/OFF control, real status (Stopped, Starting, Running, Stopping, Error), selected directory, current LAN address, active ports, enabled protocol count, active clients where supported, uptime and transfer statistics where measurable, plus shortcuts to folders, protocols, access instructions, and security.

ON must validate configuration, folder access, and network availability; start only enabled protocols; verify each listener actually binds; then publish actual status and valid addresses. OFF must stop every listener, close sessions and sockets, cancel related tasks, update notifications, and reflect the true stopped state. Handle partial startup failures honestly and provide actionable recovery. Never show Running merely because the switch was tapped.

## 3. Directory selection and confinement

Use SAF folder selection and persist URI permissions where supported. Show selected folder name and storage information when available. Permit changing folders while servers are stopped. Handle revoked permissions, removed SD cards, and inaccessible storage. Support internal and supported removable storage.

The selected root must be the security boundary for every protocol. Do not request unrestricted storage access for convenience or expose system directories, app-private files, or unrelated storage. Reject traversal such as `../`, normalize and validate every requested path, and never follow links or shortcuts outside the authorized root. Return appropriate errors for forbidden or inaccessible paths. Support selected subfolders when practical.

## 4. Protocols

Provide independent switches and actual lifecycle management per protocol. Saved preferences must be distinct from live service state. If the master server is OFF, all listeners are stopped while preferences remain saved.

### HTTP file sharing

Implement a real LAN HTTP server with browser-accessible listings, downloads, correct MIME types, Unicode/special-character-safe names, bounded-memory media streaming, HTTP Range support for seeking, and correct Content-Length/Content-Range behavior. Uploads are optional and disabled by default; if implemented, constrain destination, validate sizes and free space, and handle interrupted transfers. Prevent traversal and unauthorized access. Show the actual generated URL (example only: `http://192.168.1.20:8080/`).

### WebDAV

Implement genuine standards-compliant WebDAV using a maintained compatible implementation or a well-tested implementation. Support the methods required by advertised features, including OPTIONS, PROPFIND, GET, and HEAD; PUT only when uploads are enabled; DELETE and MKCOL only when explicitly enabled and authorized. Implement correct XML responses, status codes, path handling, and authorization. Provide desktop file-manager/client instructions. A basic HTTP listing must never be labelled WebDAV.

### SMB / Windows sharing

If feasible, implement a real SMB2/SMB3-compatible server using a suitable maintained implementation. Provide a configurable share name, authentication where supported, read-only default, explicit write permissions, correct sessions, safe shutdown, and actual connection details/instructions. Do not use SMB1. Do not advertise SMB unless real Windows clients can connect and browse. If reliable SMB is infeasible due to Android/library constraints, document it and ship working HTTP/WebDAV instead of a fake switch.

### Optional protocols

Add FTP/SFTP only if securely and independently maintainable. Prefer SFTP over unauthenticated FTP. Never enable unauthenticated writes by default; disclose encryption limitations. Avoid protocols that harm reliability, battery life, or resource use.

### Protocol cards

Show protocol/icon, switch, actual state, port, address, authentication state, permissions, and last error. Changing one protocol must not unintentionally change others. If startup fails, name the service, explain why where possible, and offer a useful recovery action.

## 5. Access guide and media

Provide current LAN address, protocol-specific URLs/ports, browser instructions, Windows/Linux/Android connection instructions, WebDAV mounting instructions, and SMB instructions only when SMB works. Add copy/share-address actions and a QR code encoding the real current HTTP URL. Connection tests must verify actual reachability where technically possible.

Explain that mutual reachability matters: hotspot behavior, client isolation, VPN routing, firewalls, and router configuration can prevent connections. Same Wi-Fi name alone does not prove devices can reach one another.

Support browser playback of compatible audio/video using correct MIME types, byte-range requests, seeking, bounded buffers, and graceful disconnect handling. Do not transcode or copy media to temporary folders by default. Explain unsupported codecs clearly.

## 6. UI/UX

Use deep navy/blue backgrounds, neon cyan accents, clean typography, strong hierarchy, rounded cards, subtle borders, restrained glow, minimal animation, high contrast, accessible touch targets, and Material 3 consistency. Avoid expensive blur and animated backgrounds.

Required screens: dashboard, directory selection, protocol management, access instructions, security settings, connection/transfer activity, diagnostics, and About/open-source licenses. Use compact navigation. Support phones/tablets, portrait/landscape, system insets, keyboard visibility, and rotation. All controls must work and have accessible labels plus loading, success, empty, and error states. Persist preferences.

## 7. Security and privacy

- Default to read-only. Explicit opt-in required for uploads, deletion, or directory creation.
- Use strong randomly generated credentials or require user setup before protected write operations; no hardcoded passwords.
- Store secrets using suitable Android security APIs. Never log passwords, tokens, or file contents. Regenerate credentials and invalidate sessions. Use constant-time credential comparison where appropriate.
- Enforce authorization on every request and protocol; confine all operations to the shared root.
- Apply request-size limits, connection limits, idle/transfer timeouts, and malformed-request defenses.
- Default to local-network-only; bind to intended LAN interfaces where supported and verify exposure. Never configure router port forwarding or expose services to the public internet.
- Disclose protocols that do not encrypt traffic; prefer encrypted transport/authentication where supported; warn before insecure legacy protocols.
- No analytics/tracking by default, cloud uploads, mandatory accounts, or unnecessary permissions. Provide a clear privacy policy.

## 8. Foreground service and lifecycle

Use a compliant foreground service for long-running sharing when required. Show a persistent notification and a Stop action. Handle backgrounding, process recreation, service disconnection, and network/folder revalidation. Restore configuration without falsely restoring a running state. Reboot startup must be opt-in and obey Android background-start restrictions. Respect notification permissions, battery policies, manufacturer restrictions, and target-SDK foreground-service requirements. Do not bypass platform restrictions or promise uninterrupted availability if the OS may terminate the process.

## 9. Network monitoring and recovery

Monitor Wi-Fi/network loss and reconnection, IP/interface changes, folder permission revocation, port conflicts, socket errors, and unexpected service termination. Record redacted diagnostics, update affected status, and retry recoverable failures with bounded exponential backoff and jitter. Revalidate network, permissions, and port binding before restarting. Stop after a reasonable retry limit and notify the user with a manual retry option. Do not restart healthy services, override disabled protocols, or silently enable insecure fallbacks. Invalidate stale addresses after network changes.

## 10. Performance and diagnostics

Optimize for ordinary and low-RAM phones. Use bounded buffers and asynchronous I/O; never load entire large files into memory. Keep work off the main thread, limit connections, close resources promptly, avoid polling and unnecessary workers, minimize dependencies, and keep animations cheap. Measure startup time, throughput, memory, and recovery with representative files; never invent benchmarks.

Centralize user-friendly errors for no network, unsupported network, missing/revoked folder access, port conflict, protocol failure, authentication failure, malformed request, forbidden path, low storage, interrupted transfer, unsupported media, service termination, permission denial, client disconnect, and IP changes. Maintain bounded logs with secrets and sensitive filenames/content redacted. Diagnostic export must be user-triggered and exclude secrets by default.

## 11. Settings and permissions

Settings should cover folder, protocol switches, ports, share name, read/write permissions, authentication and credential regeneration, connection limits, timeouts, recovery, app-start behavior, optional reboot behavior, notifications, theme, and diagnostics. Validate changes; explain when sharing must stop before a setting can apply. Never silently overwrite preferences.

Request only permissions required by implemented features. Evaluate INTERNET, ACCESS_NETWORK_STATE, ACCESS_WIFI_STATE where necessary, FOREGROUND_SERVICE and appropriate type permissions, POST_NOTIFICATIONS where required, and WAKE_LOCK only for a documented need. Use SAF; avoid MANAGE_EXTERNAL_STORAGE unless genuinely necessary and policy-compliant. Never request unrelated contacts, SMS, call logs, microphone, or camera permissions. Request discovery-related permissions only when needed and explain why.

## 12. Architecture and code quality

Separate UI/navigation, dashboard state, directory access, protocol abstractions, HTTP, WebDAV, optional SMB, authentication/authorization, network monitoring, foreground service, settings, diagnostics, recovery, and tests. Define a protocol interface with explicit start, stop, status, address, and diagnostic operations. Keep implementations independently testable. Use structured concurrency, cancellation-safe operations, deterministic cleanup, lifecycle-aware state collection, typed models, and visible error handling. Do not put all logic in one Activity or Compose screen. Document design decisions and protocol limitations.

## 13. Quality assurance

### Unit tests
Settings persistence; directory validation; traversal prevention; authentication; authorization; MIME detection; state transitions; IP changes; retry/backoff; error mapping.

### Integration tests
Start/stop each implemented server; verify ports; list and download files; stream large files; test Range/seek; test authentication and read-only restrictions; test authorized writes if present; reject forbidden paths; verify socket cleanup.

### UI tests
Master switch; directory selection; protocol toggles; security settings; copy address; errors/retry; rotation and persistence; accessibility.

### Regression tests
Repeated start/stop; Wi-Fi loss/reconnect; IP change; backgrounding; process recreation; revoked folder access; port conflicts; concurrent clients; interrupted downloads.

Run builds and tests in the available environment. Clearly disclose tests that could not be run.

## 14. Build and release

Deliver a complete Android Studio project, valid Gradle configuration, debug APK, release-ready configuration, and APK/AAB when signing permits, plus README, license (preserve any existing license unless a change is explicitly justified), privacy policy, architecture docs, build instructions, protocol support matrix, security notes, test instructions, and changelog. Never commit signing keys, passwords, tokens, or local secrets. Never claim an artifact exists unless generated and verified. Do not publish a release before checking the build and relevant tests.

## 15. Repository workflow

Before changes, inspect the repository structure/default branch, README, Gradle files, source, tests, assets, license, branches, commits, and workflows. Determine the framework, existing working features, build errors, security issues, and incomplete functionality. Preserve history and working features.

Implement missing features and verified fixes incrementally, apply the design consistently, add tests and CI where practical, update documentation, build/test, and report remaining limitations. Do not blindly replace working files, delete unrelated files, force-push, or rewrite history without explicit authorization. Use a feature branch or pull request where appropriate. Commit coherent changes with descriptive messages. Claim completion only after the operation succeeds.

## 16. Definition of done

A production-candidate release requires a successful build; real dashboard status; working SAF selection; independently verified advertised protocols; HTTP download/streaming; real WebDAV/SMB compatibility if advertised; server-side authorization; clean shutdown; safe network recovery; bounded diagnostics; no unresolved critical security issue; passing tests or documented limitations; accurate documentation; and verified release artifacts where possible.

If a feature cannot be delivered safely or reliably, document the limitation, disable misleading UI, and offer a realistic alternative.

**Final instruction:** Work directly from the existing repository. Inspect first, implement incrementally, verify every claim, and prioritize functionality, security, reliability, and performance over feature count. Deliver a working Android application, not merely a design mockup or plan.
