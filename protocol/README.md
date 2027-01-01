# Fenpo Protocol

Single source of truth for every message exchanged between Fenpo apps. Windows (C#), iPhone (Swift) and Android (Kotlin) code is generated from these files; never hand-write message types.

| File | Contents |
|---|---|
| `fenpo/v1/common.proto` | `DevicePlatform`, `Capability` |
| `fenpo/v1/hello.proto` | `Hello` (with the session's role), `Ping`, `Pong`, `Error` |
| `fenpo/v1/pairing.proto` | QR format, `PairingRequest`, `PairingResult` |
| `fenpo/v1/content.proto` | Clipboard, open URL |
| `fenpo/v1/pc_command.proto` | Commands the PC's user defined, run from the phone |
| `fenpo/v1/transfer.proto` | File transfer negotiation and progress |
| `fenpo/v1/device.proto` | Device state, PC status, ring, lock |
| `fenpo/v1/media.proto` | Now playing and media control |
| `fenpo/v1/messages.proto` | SMS over the Fenpo channel for Android phones without MAP |
| `fenpo/v1/pc_input.proto` | The phone as the PC's touchpad, keyboard and presentation remote |
| `fenpo/v1/video.proto` | Media connections: formats, `MediaStreamOpen`, `StreamPacket` |
| `fenpo/v1/camera.proto` | The phone as a webcam |
| `fenpo/v1/capture.proto` | A photo or a scanned document the PC asks for |
| `fenpo/v1/screen.proto` | The phone's screen on the PC, with control (Android) |
| `fenpo/v1/pc_screen.proto` | The PC's screen on the phone |
| `fenpo/v1/sound.proto` | The PC's sound on the phone, the phone's on the PC, and the phone as a microphone |
| `fenpo/v1/pad.proto` | The phone as a game controller |
| `fenpo/v1/pc_link.proto` | Two PCs: pairing, one mouse and keyboard |
| `fenpo/v1/phone_input.proto` | The PC's mouse and keyboard on the phone (Android) |
| `fenpo/v1/note.proto` | Notes to yourself, kept on both devices |
| `fenpo/v1/notification.proto` | Notification mirroring from Android phones |
| `fenpo/v1/pc_notification.proto` | The PC's notifications on the phone |
| `fenpo/v1/files.proto` | The PC's shared folders on the phone (Files app, Android file picker), and an Android phone's on the PC |
| `fenpo/v1/photos.proto` | The phone's photo library browsed from the PC |
| `fenpo/v1/hotspot.proto` | Joining the phone's hotspot from the PC |
| `fenpo/v1/envelope.proto` | `Envelope`, field ranges per feature group |

## Generation

| Platform | Tool | Output |
|---|---|---|
| Windows | `Grpc.Tools` (messages only, no services) in `Fenpo.Protocol.csproj` | `obj/` at build time |
| iPhone | `protoc` + `protoc-gen-swift` built from the swift-protobuf version `FenpoKit` resolves, run by `ios/scripts/generate-proto.sh` (SwiftPM build plugins cannot read files outside the package) | before building, into `ios/FenpoKit/Sources/FenpoProtocol/Generated/` (ignored by git) |
| Android | protobuf Gradle plugin, Kotlin lite (or Wire, decided in Android phase A) | build time |

Include path is this `protocol/` folder, so imports are written as `fenpo/v1/<file>.proto`.

## Pairing

- The PC answers a `PairingRequest` with a `PairingResult`. When it refuses, `failure` says why: `TOKEN_EXPIRED` (the code ran out), `TOKEN_INVALID` (already used, or not a code of this PC), `REJECTED_BY_USER`, `NO_ANSWER` (nobody answered on the PC within 60 seconds) or `OTHER_KEY` (the PC knows this `device_id` with another certificate, and its user has to forget the phone first).
- A code is used up by the first request that carries it, whatever the outcome. After any failure the phone needs a new code; sending the same one again cannot succeed.
- `NO_ANSWER` and `OTHER_KEY` came after the first released apps. A phone puts the highest `PairingFailure` value it has a text for into `PairingRequest.highest_failure`. To a phone that sends nothing there, or a lower number than the reason, the PC sends `REJECTED_BY_USER`, which released apps have always received in these two cases. Sending new values to every phone was not chosen: it would rely on how each generated library and each released app treats an enum value it does not know, and that cannot be repaired from the PC. Values added later follow the same rule.

## Sessions

- A session is a Wi‑Fi control connection after `Hello`. One phone may have several at once with the same `device_id`: its app's own and short ones from its extensions (share sheet, Files, broadcast). `Hello.session_role` says which one it is; a missing value means the app. A session never replaces another one just by being newer.
- Every session answers `Ping` with a `Pong` carrying the same nonce, extensions too. The PC pings an open session every 15 seconds and waits 10 seconds for the answer; after two misses in a row it closes the session. Any message from the phone counts as an answer, and so do bytes the phone moves on its file and media connections. When a phone opens another session, the PC pings its other ones at once and closes those that stay silent for 4 seconds.
- An app that is suspended cannot answer. Its session is closed, and it connects again when it runs.
- The PC sends its own messages to the app's session when there is one, and its answers on the session the request came on.

### A session that goes on

`CAPABILITY_SESSION_RESUME`, both sides, for the app's Wi‑Fi session (also through a VPN, a cable or the hotspot). The
connection under a session may break or be replaced by a better one; the session, its features and its messages go on.

- The phone makes a random `Hello.session_id` for a new session, with `received` 0. The PC answers with its `Hello`,
  `resumed` false. Message ids of a session count on over all its connections.
- `received` is the highest id a side has received in the session, `Hello` not counted. A side ignores a message whose id is
  not higher than that. `Ping` and `Pong` carry it too.
- Each side keeps a copy of what it sent until the other confirmed it, at most 512 messages or 8 MB; over that it forgets the
  oldest. It does not keep `Hello`, `Ping`, `Pong` and what is only true at the moment: `PcInput`, `PhoneInput`, `PeerInput`,
  `ScreenInput`, `PadState`, `PadRumble`, `PcLoad`, `PcLoadRequest`, `RequestKeyFrame`. A click or a key must not arrive seconds
  later. The release of a button or key is kept, so nothing stays held.
- To go on, the phone opens a connection, also while the old one is still open, and sends `Hello` with the same `session_id`
  and its `received`. From then on it takes nothing from the old connection. The PC closes the old one and answers `Hello`
  with `resumed` true and its own `received`. After the two `Hello`s each side sends again, in order and with their ids, the
  kept messages after the other's `received`, then whatever is new. A message older than 15 seconds is not sent again.
- `resumed` false means the PC does not know the session or had to forget a message the phone lacks. Both then start over
  under the same id: `received` is 0, nothing is sent again, and features start as with any new session.
- After a connection broke, each side waits 12 seconds before it treats the other as gone. The phone tries every way it has
  at once. What can go over Bluetooth goes there meanwhile, everything else waits in the kept messages.
- `SessionEnd` says that the sender leaves on purpose (its user disconnected, iOS is about to suspend it). Nobody waits then.
- Media connections (camera, screen, sound, microphone) that broke are opened again with the same `stream_id` within those
  12 seconds. The receiver keeps the stream open for it. The writer starts with `codec_config` and a key frame; what was
  missed meanwhile is not sent. File connections go on as in "Resuming": the sender offers again right away.

## Fenpo BLE channel

The PC is the GATT server, the phone the client. These UUIDs are fixed for every PC and every app version; the iPhone app declares the service UUID in `NSAccessorySetupBluetoothServices`.

| Item | UUID | Properties |
|---|---|---|
| Fenpo service | `1888047E-C8C5-45CC-AAEA-333A8859E79F` | Primary, advertised |
| `rx` (phone → PC) | `ECC8D0D1-990A-4B02-A4FC-49FA647E7254` | Write without response, encryption required |
| `tx` (PC → phone) | `E9EC01E0-8C02-4B8E-902C-4F113E25DFC8` | Notify, encryption required |

Requiring encryption on both characteristics makes the first access trigger iOS pairing (bonding), which the PC then uses to discover ANCS.

### Sealing

Every Envelope is sealed before it is split; the Bluetooth bond alone is not trusted.

- AES-256-GCM with `PairingResult.ble_channel_key`, delivered over TLS during pairing.
- Nonce, 12 bytes: `[1 byte sender: 0x01 phone, 0x02 PC][3 zero bytes][8 byte counter, big-endian]`.
- Additional authenticated data: the ASCII bytes `fenpo-ble-v1`.
- Sealed message: `nonce (12) || ciphertext || tag (16)`, the same layout as CryptoKit's `combined`. The receiver reads the counter from the nonce.
- Each sender keeps its counter persistent and increasing. The receiver rejects a counter less than or equal to the last one it accepted from that sender.
- A sealed message is at most 4096 bytes. Anything larger goes over Wi‑Fi; the BLE channel only tells the other side to switch.

### Chunks

A sealed message is split to fit the ATT MTU. Each write (`rx`) or notification (`tx`) is `[1 byte flags][2 byte sequence, big-endian][payload]`.

- Flags: bit 0 first chunk, bit 1 last chunk (a one-chunk message sets both).
- The sequence starts at 0 for every message.
- Payload is at most ATT MTU − 3 (ATT header) − 3 (chunk header) bytes.

### Session

The phone sends `Hello` as soon as it subscribes to `tx`, which means the encrypted bond is up. The PC answers with its own `Hello`, then `PcStatus`. `Ping`/`Pong` work on both channels.

### Wi‑Fi on demand

A phone in the background often keeps only the BLE channel (iOS suspends the app and its sockets; Android may lose its socket in Doze). When the PC has something that needs Wi‑Fi (a file, a clipboard item too large for BLE, photos, folders) and the phone has no control connection over Wi‑Fi, the PC sends `WifiWanted` on BLE and waits up to 10 seconds for the phone's Wi‑Fi `Hello` before giving up. The phone opens its control connection at once, also from the background (on iOS the BLE notification wakes the app; it holds a background task while the work lasts), and may close it again a while after the last message. A phone that does not know `WifiWanted` ignores it, and the PC gives up after the wait.

## File transfer

- The phone opens every data connection; the PC never connects to the phone and the phone never listens. A server
  socket on the phone runs into Android's local network permission, NAT and iOS background limits. The one
  exception is an Android phone whose user lets other phones use it ("A phone as the other side").
- Data connections go to the PC's control server port with the same mutual, pinned TLS 1.3 as the control connection.
  The first frame tells the two apart: `Hello` or `PairingRequest` starts a control connection, `TransferStreamHeader`
  starts a data connection.
- `TransferAccept.data_port` is set only by the PC; 0 means the control server port. The phone always sends 0.
- Phone to PC: the phone sends `TransferOffer` on the control connection, the PC answers `TransferAccept`, the phone
  opens a data connection, writes `[uint32 length][TransferStreamHeader]` and then the bytes of each file in offer order.
- PC to phone: the PC sends `TransferOffer`, the phone answers `TransferAccept`, the phone opens a data connection and
  writes `[uint32 length][TransferStreamHeader]`, then the PC writes the bytes. The direction comes from which side
  offered `transfer_id`.
- The PC accepts a data connection only for an accepted transfer that has not started yet and that belongs to the
  phone whose certificate opened the connection; anything else is closed. One data connection per transfer.
- The phone opens the data connection within 30 seconds of the accept, otherwise both sides treat the transfer as
  failed. The receiver reports `TransferProgress` on the control connection and `TRANSFER_STATE_COMPLETED` once every
  byte arrived and every given `sha256` matched, counting by the sizes in the offer, without waiting for the end of
  the stream.
- The phone reads its data connection to the end and closes it only after the PC's `COMPLETED` or `FAILED` (or a
  timeout). Closing a TLS socket that still holds unread bytes, such as TLS 1.3 session tickets, sends a TCP reset,
  which can throw away the last bytes still on their way to the PC. The PC closes after its last byte or its report.

### Resuming

- A sender that can continue sets `TransferOffer.can_resume`. When the data connection of such a transfer breaks, neither
  side reports `FAILED`: the receiver keeps the bytes it wrote and the sender offers the transfer again, with the same
  `transfer_id` and the same files, once the two are connected over Wi‑Fi.
- The receiver answers with `resume_from`, the number of bytes it already has counted over all files in offer order. The
  phone repeats it as `TransferStreamHeader.offset`, and the stream carries only the bytes after it. `resume_from` 0 is a
  start from the beginning, which is also what a receiver answers that kept nothing.
- The sender offers the same id only while the files are unchanged (size and time of last change); otherwise it is a new
  transfer. A given `sha256` is checked over the whole file, the part from before the interruption included.
- The sender gives up after 10 minutes without a new byte. The receiver throws away what it kept after an hour, on
  `TransferCancel`, and when the files of a repeated offer differ from the first.
- An app from before this field does not set it and is not offered a transfer twice; a receiver from before it answers
  without `resume_from`, so the sender starts again from the beginning.

### Photo backup

- `CAPABILITY_PHOTO_BACKUP` is the PC's; the switch is on the phone. The phone offers one new item at a time with purpose
  `PHOTO_BACKUP` and `taken_at`, only over Wi‑Fi. The PC saves it under its backup folder by year and month and accepts
  without asking.
- When a file with the same name and size is already there, the PC answers `accepted` with `already_have` and the phone
  goes on to the next item. A PC that turned the backup off answers `accepted` false, and the phone waits for the next
  connection.

### Pausing

- `CAPABILITY_TRANSFER_PAUSE`, both sides, for transfers whose offer has `can_resume`. `TransferPause` `paused` true may
  come from either side; the data connection closes, neither side reports `FAILED`, and both keep what they have. The
  limits of 10 minutes and an hour do not run while paused; after a day the transfer ends as cancelled.
- `paused` false may come from either side too. The sender then offers the transfer again as after an interruption. A
  sender with other transfers waiting may start those first.
- The state is sent once more after `Hello` when a side changed it while the two were apart. The newer wish wins: a side
  that gets the opposite of what it holds takes the other's.

## Notification mirroring (Android)

Only Android phones send their notifications over the Fenpo channel (`CAPABILITY_NOTIFICATION_MIRROR`); the iPhone's come through ANCS.

- After `Hello`, on that channel, the phone sends a snapshot: `PhoneNotification` with `pre_existing` for every current notification, then `NotificationSnapshotDone`. The PC removes that phone's keys it did not receive since the snapshot started and does not pop up `pre_existing` ones. The snapshot is idempotent; the phone may skip it on BLE while Wi‑Fi is up.
- Then the phone sends one `PhoneNotification` for each new or updated notification and `NotificationRemoved` when one is gone, on its best open channel. The `key` identifies a notification. `seq` grows with every such message across both channels; the PC ignores a message for a key whose `seq` is not newer than the last it saw and remembers removed keys for a few minutes, so a late update cannot bring a removed notification back.
- `category` comes from Android's `Notification.category`: `call` is `INCOMING_CALL` (the PC shows it in the Island with its actions), `missed_call` `MISSED_CALL`, `msg` and `social` `SOCIAL`, `email` `EMAIL`, `event`, `reminder` and `alarm` `SCHEDULE`, `navigation` `LOCATION`, anything else `UNSPECIFIED`.
- The PC answers with `DismissNotification` (only for `dismissible` ones) or `RunNotificationAction` (`reply_text` for actions with `accepts_reply`). A notification or action that no longer exists is answered with `Error` `INVALID_REQUEST`.
- `content_hidden` means Android withheld the content (one-time codes, lock screen privacy); the PC says so instead of showing an empty notification.
- App icons are not repeated in every notification: the PC sends `AppIconRequest` for an `app_id` it has not cached and the phone answers with `AppIcon` (64x64 PNG).
- On the BLE channel a `PhoneNotification` must fit the 4096-byte sealed limit: the phone drops `large_icon_png` first, then shortens `text` and `messages`. An `AppIcon` that does not fit waits for Wi‑Fi.

## Media (phones and PC)

- `CAPABILITY_MEDIA`: each side may report its own `MediaState` and control the other with `MediaCommand`. The iPhone's media still comes through AMS: an iPhone that offers `CAPABILITY_MEDIA` only receives the PC's `MediaState` and sends `MediaCommand` (the PC tab's player), and never sends a `MediaState` of its own.
- `MediaState` goes after `Hello` and on every change of track, play state or volume, on the best open channel. Position is not streamed; the receiver advances `position_ms` from `position_at` while `playing`.
- `artwork_jpeg` is left out on BLE; the same state is sent again with artwork once Wi‑Fi is up.
- A `MediaCommand` with nothing to control is answered with `Error` `UNSUPPORTED`.

## Media connections (camera, screen and sound)

- Video and audio never travel on the control connection. The phone opens a separate TLS connection to the PC's control server port, with the same pinned certificates, when it reports `STARTING` with a `stream_id`.
- First frame: `[uint32 length][Envelope]` whose body is `media_stream_open` (so the PC tells it from `Hello` and from `TransferStreamHeader`). Then every frame is `[uint32 length][StreamPacket]` until the phone closes the connection.
- The PC lists what it can decode in `accepted` (`CameraStart`, `ScreenStart`), in its order of preference; the phone takes the first it can encode. H.264 (Annex-B, Baseline or Main, no B-frames, so presentation and decode order match) is the default; HEVC only when listed, because many PCs lack its decoder. For audio the PC prefers `PCM_S16LE` 48 kHz on a LAN, `AAC` (raw access units, config in `codec_config`) otherwise.
- Key frames about every 2 seconds, and at once when the PC sends `RequestKeyFrame` (after a decode error or a resize). Camera 1080p30 aims at 6 Mbps with a 1.5 Mbps floor; the screen 4 to 8 Mbps, at most 1920 px on the long side. The phone lowers the bitrate when the connection falls behind.
- A `StreamPacket` frame is at most 4 MB; every other frame of the protocol at most 1 MB.
- `codec_config` comes before the first key frame and again before every later key frame, so the PC can join after a loss. When the connection falls behind, the phone drops video frames instead of queueing them; audio is never dropped.
- With `STREAM_KIND_PC_SOUND` and `STREAM_KIND_PC_SCREEN` the roles turn around on the same connection: after the phone's
  first frame the PC writes the `StreamPacket` frames, the timestamps are the PC's, and `RequestKeyFrame` goes to the PC.
  The PC closes a connection whose `stream_id` it did not give out.
- Timestamps are the phone's monotonic microseconds; the PC uses them only relative to each other.

### Pictures as datagrams

A lost packet holds up everything behind it on a TCP connection. The PC's screen may therefore go over UDP, while the media
connection stays open for the sound and as the way back.

- Whoever opens the media connection for `STREAM_KIND_PC_SCREEN` binds a UDP port and sends it with a fresh random key in
  `MediaStreamOpen.datagrams`. The key travels inside TLS between two paired devices and is good for that one connection; a
  connection that takes its place brings another. The PC refuses a key it has already used.
- A datagram is `[uint64 number, big-endian][ciphertext][tag (16)]`: AES-256-GCM, nonce `[sender][0 0 0][number]` with the
  sender byte of the BLE channel (`0x01` for the opener, `0x02` for the PC that shows its screen), additional data
  `fenpo-media-v1`. Each side counts its own from 1. The plaintext is a `MediaDatagram`. At most 1200 bytes, so it fits a VPN.
- The PC sends first, from a port of its own to the address of the connection, so its firewall lets the answers in. The
  opener answers to where the newest datagram came from. What does not open, or is not newer, is no reason to answer.
- The PC sends `DatagramProbe` every 100 ms for the first seconds, later every 2 seconds, and the pictures on the
  connection. With the first `DatagramReport` the pictures move to datagrams, starting with a key frame. Without a report for
  1.5 seconds they move back, again with a key frame. A receiver drops a picture that is not newer than the last it showed.
- A report goes out for every probe, at once when something is missing, and every 50 ms while pictures come. The PC sends
  missing pieces again while it has them. When a picture is not whole 250 ms after a later one came, the receiver asks for a
  key frame and shows nothing until it is there. After the last picture the PC probes within 30 ms, so that its loss is
  noticed on a screen that rests.
- The PC lowers the bitrate when datagrams take longer than before or more than one in twenty is lost.

## Camera

- The PC sends `CameraStart` when an app opens Fenpo Kamera (`consumer` is shown on the phone, e.g. "Teams'te canlı").
- Android opens the camera only after a tap on the phone: the phone answers `CameraStatus` `WAITING_FOR_TAP` and shows a "Start camera" notification, then reports `STARTING` with `stream_id`, opens the media connection and reports `STREAMING`.
- The camera's microphone needs a virtual microphone on the PC, which Windows offers only through an audio driver; until the PC has one it does not ask for audio in `accepted`.
- `CameraSettingsChange` goes both ways for facing, zoom, microphone and center stage; the phone confirms what it applied with `CameraStatus`. Either side may send `CameraStop`; the phone then reports `STOPPED` and closes the media connection.

- `CameraSettings.picture_height` 2160 asks for a 4K picture, in `CameraStart` or while the camera runs; then the phone starts
  its encoder again on the same connection, sends `codec_config` and a key frame, and says the new size in `CameraStatus`. It
  streams 1080 when the camera, the encoder or the heat does not allow more, and says that too. 4K H.264 (level 5.1) aims at
  25 Mbps with a 10 Mbps floor. `CameraStatus.max_picture_height` tells the PC whether to offer it.

## A photo or a document for the PC

- `CAPABILITY_CAPTURE` is the phone's. `CaptureRequest` goes on the best open channel. The phone shows a notification, or
  its camera when Fenpo is on the screen; it never takes a picture without its user.
- `CaptureStatus` says where it is: `WAITING_FOR_TAP`, `OPEN`, and `CANCELLED` or `FAILED` when nothing will come. After
  `OPEN` the PC sees to Wi‑Fi (`WifiWanted`), because the file goes over Wi‑Fi only. A photo is one JPEG, a document one
  PDF. Either comes as a `TransferOffer` with the request's `transfer_id`, which the PC accepts without asking. The phone
  waits up to a minute for Wi‑Fi before it reports `FAILED`.
- While the PC waits, it sends the same request again after each `Hello` of that phone, for a phone that was away or was
  restarted. The phone knows the request by its `transfer_id`: it repeats its last `CaptureStatus` and does not ask its
  user twice, and it does not answer at all while the file is on its way. A phone whose request waits or whose camera is
  open also repeats its state after each `Hello`: a PC that gave up meanwhile answers with `CaptureCancel`.
- Both sides give up when no camera was opened within 10 minutes, and the PC an hour after it asked, so a long document is
  not cut off. A PC that gave up answers a later `WAITING_FOR_TAP` or `OPEN` with `CaptureCancel` and declines the offer.
- An answer other than one JPEG or one PDF is not opened or announced. A transfer that stands still for 10 minutes ends
  the request on the PC.
- A phone that may not show notifications reports `FAILED`, unless Fenpo is on its screen.

## Screen mirroring (Android)

- The PC sends `ScreenStart`. Android asks for consent on the phone every time: `ScreenStatus` `WAITING_FOR_CONSENT`, then `STREAMING` with `stream_id` and the media connection. A rotation changes `video` and starts with a new key frame on the same connection.
- With `audio`, the phone also sends its own sound (Android's playback capture; apps that forbid capture stay silent), played on the PC.
- When the phone locks, Android ends the capture: `PAUSED_LOCKED`. Mirroring resumes only with a new consent on the phone.
- `ScreenInput` points are fractions of the streamed frame (0..1 from the top left). Control needs Fenpo's accessibility service on the phone; `control_available` says whether it is on, and input without it is answered with `Error` `UNSUPPORTED`. Windows that protect their content (`FLAG_SECURE`, banking apps) arrive black.

## Messages (Android without MAP)

- With MAP on the phone the PC reads and sends messages over classic Bluetooth and does not use these. `CAPABILITY_MESSAGES` is for phones whose Bluetooth has no message access.
- The PC asks with `SmsSyncRequest` (conversations, newest first) and `SmsMessagesRequest` (one conversation, paged by `before`). The phone pushes every new incoming or outgoing message as `SmsMessage`, and the status changes of sent ones (`PENDING`, then `SENT` or `FAILED`).
- `SmsSend` is answered with `SmsSendResult`; the stored message follows as `SmsMessage`.
- Android does not let an app that is not the default SMS app mark messages read, so there is no "mark read". MMS content and RCS are not available to other apps; the PC says so in the conversation.
- Contact names come from the PC's phone book (PBAP); the phone sends numbers only.

## PC input (touchpad, keyboard, presentation remote)

- `CAPABILITY_PC_INPUT`, phone → PC only. The PC injects `PcInput` into the current Windows session; it ignores input while the session is locked (the phone can still send `LockPc`).
- Pointer moves are relative, in the PC's pixels after the phone's speed setting, summed on the phone and sent at most 60 times a second. A drag is `PRESS`, moves, `RELEASE`. Scrolls are in wheel notches and may be fractional.
- Pointer moves are in the phone's pixels after its speed setting; the PC adds its own acceleration.
- Text goes as Unicode, so it does not depend on the PC's keyboard layout; `PcKey` is for keys that are not text, with modifiers, a phase (tap, down, up) and optionally a Windows virtual-key code.
- The presentation remote sends `presenter` (next, previous, start, end, black; the PC maps them to Right, Left, F5, Esc, B), `laser` (a dot the PC draws at a point of its primary screen) and `keep_awake` (the PC's screen stays on until it is turned off or the phone disconnects).
- Every paired phone with the control permission is accepted, also several at once. Input does not reach elevated windows or the secure desktop (Windows UIPI).
- Input goes on the best open channel in order; over Bluetooth only, the phone may send fewer moves.

## PC notifications on the phone

- `CAPABILITY_PC_NOTIFICATIONS`, PC → phone. The PC reads its own notifications through the Windows notification
  listener, with its user's permission, and sends only those of the apps its user picked in Fenpo.
- `PcNotification` goes on the best open channel when it appears, `PcNotificationRemoved` when it is gone on the PC.
  The phone shows a local notification and removes it again. On BLE the message must fit the sealed limit: no
  `app_icon_png`, shortened `text`. The phone caches icons per `app_id`.
- On iOS the BLE channel is what wakes Fenpo in the background, so a notification arrives while the app is not open.

## The PC's shared folders on the phone

- `CAPABILITY_FILE_PROVIDER`. The iPhone shows them in the Files app (File Provider extension), Android in the system
  file picker (DocumentsProvider). The PC shares only the folders its user picked; nothing else is reachable.
- Paths are relative to the shared folders with `/` between parts; `""` lists the shared folders. The PC answers an
  absolute path, `..`, a path through a link or one that leaves a shared folder with `Error` `INVALID_REQUEST`, and a
  missing item the same way.
- `FolderListRequest` → `FolderListing`, `FileThumbnailRequest` → `FileThumbnail`, `FileChange` → `FileChangeResult`,
  all with the request's `reply_to`. A deleted item goes to the PC's Recycle Bin.
- Contents are ordinary transfers. Download: the phone sends `FileFetch` with its own `transfer_id`; the PC answers with
  a `TransferOffer` carrying that id, the phone accepts it without asking and opens the data connection as for any PC
  to phone transfer. Upload: the phone's `TransferOffer` sets `destination_path`; a name that exists gets " (2)".
- `FolderChanged` tells the phone that a folder it listed changed on the PC, so it lists it again.
- One message holds at most 1 MiB. A folder that does not fit is cut and `FolderListing.truncated` says so.

## The phone's folders on the PC

- `CAPABILITY_PHONE_FOLDERS`, Android. The messages of the section above with the roles turned round, on the control
  connection over Wi‑Fi only; on BLE the phone answers `Error` `BUSY`. An iPhone app cannot reach other apps' files.
- `FolderListRequest` with `""` lists the folders the phone's user picked in Fenpo; an empty list means none is picked yet.
  Every other `path` is one the phone gave out. The PC sends it back unchanged and never builds one: the names it shows
  come from `FolderEntry.name`, the way back up from what it opened before.
- The PC may only read unless the phone's user allowed changes; then nothing is `read_only`. A change that is not allowed
  is answered with `FileChangeResult.ok` false, an upload with `accepted` false.
- `FileFetch` with the PC's `transfer_id`, for one file or several (`more_paths`) → one `TransferOffer` with that id,
  accepted without asking. A `TransferOffer` from
  the PC with `destination_path` goes into that folder instead of `Download/Fenpo`.
- An upload is not listed until it is whole. A folder the phone cannot read is answered with `Error`, never as an empty
  one. `FolderListing.left_out` counts what a copy of the folder will not have; the PC tells its user.
- `FILE_CHANGE_KIND_DELETE` cannot be undone on Android, so the PC asks its user first.

## Photo library from the PC

- `CAPABILITY_PHOTOS`, while Fenpo on the phone runs. Lists and thumbnails go only over Wi‑Fi; on BLE the phone answers
  `Error` `BUSY`.
- `PhotoListRequest` pages the library newest first (`before`, at most 200 per page) → `PhotoList` with `access`
  (`DENIED` has no items; the PC tells its user to allow photo access on the phone).
- `PhotoThumbnailRequest` (at most 60 ids) → one `PhotoThumbnail` per id. `PhotoFetch` with the PC's `transfer_id` →
  the phone offers the originals in one `TransferOffer` with that id and the PC accepts it without asking.
- `CAPABILITY_PHOTO_ALBUMS`: `PhotoAlbumsRequest` → `PhotoAlbums`, and the `album_id`, `kind` and `query` of
  `PhotoListRequest`. The PC sends those only to a phone that offers it; an older phone would answer with the whole library.

## PC commands

- `CAPABILITY_PC_COMMANDS`. The PC sends `PcCommandList` after `Hello` and on every change, on the best open channel. The
  phone knows ids and names only; what a command does stays on the PC and is defined there.
- `RunPcCommand` → `PcCommandResult` with the same `reply_to`. `STARTED` says that Windows started it, not that it ended.

- `icon` is one of `terminal`, `play`, `stop`, `folder`, `globe`, `music`, `volume`, `mic`, `screen`, `lock`, `moon`,
  `power`, `camera`, `game`, `mail`, `chat`, `code`, `print`, `star`, `home`, `light`, `keyboard`. `color` is 1 pink,
  2 orange, 3 green, 4 blue, 5 indigo, 6 violet, 7 slate, 8 amber. The phone shows the commands as a board of buttons in
  the order of the list. What a command does stays on the PC.

## Sound

- `CAPABILITY_PC_SOUND` is the phone's. Either side starts it: the phone with `PcSoundRequest`, the PC on its own. The PC
  answers with `PcSound` `on` and a `stream_id`, and the phone opens the media connection. The sound is `PCM_S16LE` 48 kHz
  stereo in packets of 20 ms; the phone says so in its `MediaStreamOpen`. A PC that plays nothing sends nothing.
- The phone keeps about 100 ms in hand and drops the oldest sound when it falls behind. It stops at a phone call, and when
  its user stops it from the notification or the lock screen. It never starts by itself after a reconnect.
- The PC may turn its own speakers down meanwhile, and turns them up again when the connection ends for any reason.
- `CAPABILITY_PHONE_SOUND` is an Android phone's: `PhoneSoundRequest`, the phone asks its user, `PhoneSoundStatus`
  `STREAMING` with a `stream_id`, and the phone writes on the connection. Apps that forbid capture stay silent. It does not
  run together with screen mirroring, which has its own sound.
- Both directions never run at once: the later one ends the earlier.

## The phone as a microphone

- `CAPABILITY_PHONE_MIC` is the phone's. The PC starts it with `PhoneMicRequest`, or the phone with a `PhoneMicStatus`
  `STREAMING` and a `stream_id` of its own; then the phone opens the media connection with `STREAM_KIND_PHONE_MIC`.
  `PCM_S16LE` 48 kHz mono in packets of 20 ms. Muting on the phone keeps the connection and says `muted`.
- Windows has no way for an app to be a microphone, so the PC plays the sound into a virtual cable its user installed.
  `PhoneMicPlace` tells the phone whether there is one. The PC keeps about 60 ms in hand and drops the oldest sound when it
  falls behind.
- It may run together with the camera and the PC's sound, not with a second microphone stream.

## The PC's screen on the phone

- `CAPABILITY_PC_SCREEN` is the PC's and offered only while its user allows it. When that changes the PC sends its `Hello`
  again. The PC shows that a phone is looking for as long as it does.
- `CAPABILITY_PC_SCREEN_ASK` is the PC's too, and there whether its screen is allowed or not. With it a phone that is not
  allowed may still send `PcScreenStart`. The PC shows its user a question, answers `ASKING`, and then `STREAMING` or
  `NOT_ALLOWED`. Yes turns the PC's setting on, so its `Hello` comes first; no answer within 60 seconds is a no, and for 30
  seconds after a no it is not asked again. A locked PC asks nothing and answers `LOCKED`. What the phone types and clicks
  does not count while the question is open: only the PC's own user can answer. `PcScreenStop` takes the question back.
- `PcScreenStart`, `PcScreenStatus` `STREAMING`, then the media connection within 10 seconds. H.264, as large as
  `max` asks for and at most the monitor's own size (3840 px on the long side; up to 1.0.17 the PC sends at most 1920 px), as
  many frames a second as it asks for (up to 120, 60 above 2560x1600). A still screen sends nothing; the PC sends a key frame when the phone asks.
- One phone at a time. `LOCKED` ends the stream; the PC's lock screen and the questions for administrator rights cannot be
  shown.
- Touches go back as `PcInput`: `point` puts the pointer on a place of the shown monitor, then `click`, `scroll`, `key` and
  `text` as always. The PC's own switch for phone input counts here too.
- With `CAPABILITY_PC_POINTER` a phone with a mouse attached sends `PcScreenPointer` `phone_draws` and shows a pointer of its
  own where the mouse is, in the shape the PC names in `PcPointerShape`; the PC leaves its pointer out of the picture, except
  for shapes it has no name for (`IN_PICTURE`). Once a finger is used again the phone gives the pointer back.
- With `CAPABILITY_EXTRA_SCREEN` the phone may ask for a screen of its own (`PcScreenStart.extra`). The PC adds one of the
  size nearest to the phone's, next to the others, streams it and takes it away when the stream ends for any reason. When it
  cannot, it answers `FAILED`, and the phone may ask again without `extra`. The capability comes and goes with the driver;
  the PC sends its `Hello` again then.

## The PC's mouse and keyboard on the phone (Android)

- `CAPABILITY_PHONE_INPUT` is the phone's and offered while Fenpo's accessibility service is on. When that changes the phone
  sends its `Hello` again.
- The PC keeps the pointer at the edge, sends `PhoneInputStart` and, once `active` came, everything its mouse and keyboard
  do as `PhoneInput`, summed to at most 60 moves a second. Nothing reaches the PC's own windows meanwhile.
- The phone draws the pointer. `LEFT` down and up is a tap, held without moving a long press, moved a swipe; `RIGHT` is
  back, `MIDDLE` home. A wheel turn scrolls under the pointer.
- With `CAPABILITY_INPUT_EDGES` the phone may lie above or below the PC's screens too: the pointer comes in at its `BOTTOM` or
  `TOP`, and `y` counts from the left. The PC does not send these edges to a phone without it and tells its user why.
- It ends when the pointer leaves over the edge it came in at (`left_over_edge`), with `PhoneInputStop`, or when the
  connection ends. The PC always lets its mouse go within a second then, and Ctrl+Alt+Esc on the PC lets it go at once.

## The phone as a game controller

- `CAPABILITY_PAD` is the PC's. `PadOpen`, then `PadStatus` `OPEN` with the mode, then `PadState` as it changes: always the
  whole state, at most 120 a second, and at least one a second while anything is held. The control connection carries it.
- `CONTROLLER` needs a driver on the PC. Without it the PC opens `KEYS` and says `controller_missing`: the left stick and the
  cross press W, A, S and D or the arrows, the right stick moves the mouse, the triggers are its buttons. The PC's user can
  change the keys there.
- The PC lets everything go when the connection ends, on `PadClose`, and when nothing came for three seconds while something
  was held. `PadRumble` comes at most 30 times a second.
- One phone is one controller; opening it again starts over.

## Notes to yourself

- `CAPABILITY_NOTES`, both sides, only over Wi‑Fi. After `Hello` each side sends all its notes, at most 200, the last
  edited first, then the changed ones as they change. `edited_at` decides; at the same time the greater `text`
  (compared by UTF-8 bytes) wins, and `deleted` wins over any text.
- A side with more than 200 notes drops the oldest from its message, never from its list.
- Notes are kept encrypted on the PC like its other lists, and in the app's own storage on the phone.

## The phone's brightness and volumes from the PC (Android)

- `CAPABILITY_PHONE_SETTINGS`: `PhoneSettings` after `Hello` and on every change, `PhoneSettingsChange` back. Brightness needs
  Android's permission to change system settings and silence access to Do Not Disturb; without them the phone says so and
  its user is led there from Fenpo on the phone.

## How busy the PC is

- `CAPABILITY_PC_LOAD` is the PC's. The phone sends `PcLoadRequest` while its user looks at it. Nothing is measured otherwise.

## Calling a number from the PC

- `CAPABILITY_DIAL` is the phone's. `DialNumber` goes on the best open channel; the phone shows a notification and opens its
  dialer with the number only when the user taps it. It never calls by itself, and accepts digits, `+`, `*` and `#` only.

## Waking the PC

- `PcStatus.wake_targets` lists the network adapters that Windows lets wake the PC. The phone stores the last list with the
  pairing and, when the PC is not reachable, sends the magic packet over UDP port 9 to `broadcast` and to `address`.
- iOS needs a special right for broadcasts, so an iPhone without it sends to `address` only, which works while the
  router still knows the PC.

## Hotspot

- `CAPABILITY_HOTSPOT`. Apps cannot read the hotspot's name and password or turn it on, on iOS or Android, so the
  phone's user types them into Fenpo once. The phone sends `HotspotInfo` after `Hello` and on every change (`cleared`
  when removed); the PC keeps them with DPAPI and adds the Windows Wi‑Fi profile itself.
- "Connect to hotspot" on the PC sends `HotspotRequest`. The phone answers `HotspotStatus`: `ASKED_USER` after showing
  a notification that opens its hotspot settings (Android) or says where it is (iOS), `ON` when it knows the hotspot is
  on, `NOT_SET_UP` without saved details. The PC joins as soon as the network is in range, for up to a minute.

## Screen mirroring from the iPhone

- Only the iPhone's user can start a ReplayKit broadcast. A `ScreenStart` is answered with `WAITING_FOR_CONSENT` and the
  iPhone shows how to start it; once it runs, Fenpo's broadcast extension opens the media connection and the iPhone
  reports `STREAMING` without a `ScreenStart`. There is no control from the PC: `control_available` is false and
  `ScreenInput` is answered with `Error` `UNSUPPORTED`.

## Proximity

- An Android phone does not advertise by itself, so the PC cannot measure it the way it measures an iPhone (DECISIONS #29). The phone reads the RSSI of its BLE link to the PC and sends it as `DeviceState.ble_rssi_dbm`, at most every 5 seconds and only when it moved by 4 dB or more, or every 30 seconds.

## Rules

- This is a draft of version 1. Until the first public release, fields may change; after that, only additive changes.
- Never reuse or renumber a field. Remove with `reserved`.
- New features get a `Capability` value and stay inside their `Envelope` field range.
- A protocol change is its own commit (`protocol: ...`) and updates `docs/ARCHITECTURE.md` in the same commit.

## Going on with a page

- `CAPABILITY_OPEN_ITEM` is offered by a side that can say what page its user has open: the PC while its user allows it, an
  Android phone while Fenpo's accessibility service is on and its user allows it. An iPhone only asks, and shares from Safari.
- `OpenItemRequest` is sent when the user looks for it: they open the place in Fenpo where it is offered, or press its button.
  It is never repeated by itself. `OpenItem` goes back with `reply_to`, on the same channel.
- Only the browser window used last is told, and only its address and title. A private window gives `PRIVATE`. Neither side
  keeps the address, writes it to its log or sends it anywhere else.
- For a video the answering side puts the time into the address where the site has a way for it (`t` on YouTube and Vimeo).

## A thrown photo

- `CAPABILITY_THROW` is the PC's. The phone sends the photo as any other file, with `TransferOffer.thrown`. The PC shows the
  preview flying in at the place, angle and speed it left the phone, and the photo in the same place once it is there. To a
  PC without the capability it is an ordinary transfer.

## A phone as the other side

An Android phone may take the PC's side for other phones, so that they use it the way they use a PC. No message is new.

- Off until its user turns it on. It then listens with mutual TLS 1.3 on every address it has except the ones on the mobile
  network, and stays on the same port. DNS-SD announces it without the PCs' `pc` entry. A PC never connects to it, and what
  another phone may do here says nothing about what a PC may do.
- Pairing: it shows the PC's QR code with its own `device_id`, name, addresses and certificate. The code is good for one
  request and ends when it leaves the screen; the phone's user answers the question for each new phone within 60 seconds.
  `PairingResult` carries a `ble_channel_key` that nobody uses, because phones do not talk to each other over Bluetooth.
- `Hello.platform` is `ANDROID`. The other phone shows a phone then, and offers only what this one has a capability for:
  `CLIPBOARD`, `FILE_TRANSFER`, `DEVICE_STATE`, `PC_SCREEN`, `PC_SCREEN_ASK` and `PC_INPUT`. It sends its `Hello` again when
  one of them comes or goes.
- The other phone opens every connection, data and media connections included. It pings; silence for 90 seconds ends the
  session. A new session of a phone takes the place of its earlier one.
- Clipboard: each side sends its own. `ClipboardRequest` is answered with `UNSUPPORTED`, as Android does not let an app read
  the clipboard in the background.
- Screen: `PcScreenStart` as with a PC. Without `PC_SCREEN` the answer is `ASKING` until the user allowed Android's capture on
  this phone. One phone looks at a time. When this phone is turned, the size in the stream changes with it.
- Input: `PcInput` only while that phone looks at the screen and the user allowed it. `point` and `click` are a finger, a held
  button is a finger that stays down, and a right click is a long press. Text goes into the field that has the focus.
  `PC_KEY_CODE_ESCAPE` is Back, `PC_KEY_CODE_WINDOWS` and the middle button are Home, and Alt+Tab shows the recent apps.
- Removing a phone ends its session with `ERROR_CODE_NOT_PAIRED`.

## Two PCs

- `CAPABILITY_PC_LINK`. Each PC is a server for the other as it is for a phone, on the same port with the same mutual TLS 1.3.
  Paired PCs are kept apart from phones: a phone's certificate opens nothing here, and a PC's opens no phone feature.
- Pairing: a PC finds others with DNS-SD (TXT `pc=1`) or by address, connects and sends `PcPairStart`. After `PcPairNonce` and
  `PcPairReveal` both show six digits: the first 8 bytes, big-endian, of SHA-256 over `fenpo-pc-pair-v1`, the asking PC's
  certificate hash, the other's, the asking PC's nonce and the other's, modulo 1 000 000. Both users compare and accept within
  60 seconds. A reveal that does not match its commitment ends it. One attempt at a time, and nothing is kept unless both
  accepted. A PC answers `PcPairStart` only while its user has the page for it open.
- Both paired PCs try to connect. When two connections meet, the one opened by the PC with the lower `device_id` stays.
  After `Hello` each sends `PeerPermissions`, and `DeviceState` with its addresses for the next
  time. The receiver enforces the permissions; the sender uses them only to show what works.
- One mouse and keyboard: the PC whose mouse it is keeps the pointer at the side, sends `PeerInputStart` and, once `active`
  came, `PeerInput`, moves summed to at most 125 a second. The other PC moves its pointer and presses keys by scan code.
  When the pointer goes out at the side it came in at, or at the far side while `more` is set, it answers `active` false with
  `left_over`; the first PC takes it back or hands it to the PC that stands there. Everything held is let go when it
  ends for any reason. Ctrl+Alt+Esc brings it home at once.
- With `CAPABILITY_INPUT_EDGES` on the other PC the pointer may also come in and leave at the top and bottom, and `exits` names
  the parts of its sides where something stands; everywhere else the pointer stays. Without it `left_over` is only a side, and
  the first PC takes what stands nearest there.
- Clipboard: `ClipboardItem` when the clipboard changed, text, links and images up to 1 MB. Not while `sensitive`.
- One PC's screen in a window of the other: `PcScreenStart`, `PcScreenStatus`, then the PC that watches opens the media
  connection. Up to 3840 px on the long side and 60 frames a second. With `MediaStreamOpen.audio` `PCM_S16LE` (48 kHz, two
  channels) the watched PC's sound comes on the same connection as packets of the audio track; none while it is silent. Input comes as `PeerInputStart` without `edge` and
  `PeerInput` with `point`. The watched PC shows who watches for as long as it lasts, and `LOCKED` ends it.
