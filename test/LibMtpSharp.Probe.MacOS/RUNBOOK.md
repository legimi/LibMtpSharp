# Kindle MTP probe — runbook for a Claude Code session

You are helping the Legimi desktop team (Redmine #45333) learn how a specific Kindle behaves over MTP on macOS.
You run a read-mostly probe against a Kindle attached to this Mac and report the results. You do not change any
application code.

## Safety rules (non-negotiable)

- The probe only **reads** real books. Every write goes to files it creates itself (`probe-*` in `documents/`) and
  deletes at the end. Do not modify the probe to write anywhere else.
- Never close the MTP device in your own code (`Dispose`, `LIBMTP_Release_Device`): it resets USB and the Kindle
  disappears for ~10 s. The probe already avoids it.
- Before running, ask the human to quit **Legimi**, **Android File Transfer**, **Calibre**, **OpenMTP** and any
  other app that talks to the Kindle. Only one app can hold the MTP session on macOS.
- After the run, ask the human to **unplug and replug** the Kindle. The duplicate-name test leaves nameless, empty
  object ids in the current MTP session; they are not files and disappear after reconnecting.

## 1. Collect the context

Ask the human (or read it yourself where possible):
- Kindle model and generation, and firmware version (Kindle: Settings → Device Options → Device Info).
- Mac: `uname -m` (arm64 / x86_64), `sw_vers -productVersion`.
- Whether the Kindle shows up as a disk in Finder (then it is in Mass Storage mode, and this probe does not apply —
  stop and report that).

## 2. Get the code and the native libraries

```bash
git clone -b sprint206_45333 https://github.com/legimi/LibMtpSharp.git
git clone -b sprint206_45333 --depth 1 https://github.com/legimi/legimi.mobile.git   # only for the dylibs
```
Native libraries to use (the ones the app ships — universal, macOS 12+, libmtp 1.1.23 / libusb 1.0.30):
`legimi.mobile/Platform/src/Mobile/Legimi.Client.Mac/libs/mtp/libmtp.9.dylib` (with `libusb-1.0.0.dylib` in the
same folder). Do **not** use Homebrew's libmtp: results would not describe the app.

Requires the .NET 10 SDK for the Mac's own architecture (`dotnet --info`). On an Intel Mac, use the x64 SDK.

## 3. Build and run

```bash
cd LibMtpSharp
dotnet build test/LibMtpSharp.Probe.MacOS
LIBMTP_PATH="$PWD/../legimi.mobile/Platform/src/Mobile/Legimi.Client.Mac/libs/mtp/libmtp.9.dylib" \
  dotnet run --no-build --project test/LibMtpSharp.Probe.MacOS | tee probe-output.txt
```
If the Kindle has no `.azw` book in `documents/`, the probe stops with "No .azw book". Then provide any Kindle
`.azw` file (ask the human for one; it is only uploaded as `probe-src.azw` and deleted afterwards):
```bash
PROBE_BOOK=/path/to/some-book.azw LIBMTP_PATH=... dotnet run --no-build --project test/LibMtpSharp.Probe.MacOS | tee probe-output.txt
```
The run takes ~10 s. The `cleanup.leftover=0` line must be present at the end; if not, report it.

## 4. Optional: cable-pull test (needs the human)

Purpose: does an interrupted **overwrite** (upload over an existing name) keep the original when the cable is
pulled, not just when the transfer is cancelled? Temporarily raise `ThroughputSize` in `Program.cs` to
`200 * 1024 * 1024` so the "Send same name, cancelled at half" step lasts a few seconds, remove the cancel
(`() => false` instead of `() => src.Cancelled`), run, and ask the human to pull the cable as soon as
`SendFileFromStream(probe-overwrite.bin...` for the second upload starts. Replug, then list `documents/` and report
whether `probe-overwrite.bin` still has its original size and content (`0xAA` bytes), and delete it. Revert the
`Program.cs` changes afterwards.

## 5. Report back

Most useful next: an older MTP Kindle such as Paperwhite 11th generation (2021) or Kindle 11th generation (2022).

Send the human this, ready to paste into Redmine #45333:
- Kindle model, generation, firmware; Mac arch and macOS version.
- The full block between `==== SUMMARY` markers.
- The `device=` line (VID/PID) and the last line naming the device.
- Anything unexpected (failed steps that are not in the "known" list below, leftovers, crashes).

Known results on the reference device (Kindle Paperwhite 12th generation, PID 0x9981 — libmtp names it Kindle Scribe; arm64): `GetPartialObject` works; `SendPartialObject`
unsupported; `SetFileName` fails with PTP 0x201C; `GetFileListing` returns 0 objects (uncached session — expected);
same-name upload creates one file behind two ids; an interrupted overwrite keeps the original; ~21 MB/s both ways.
Differences from this list are exactly what the team needs.
