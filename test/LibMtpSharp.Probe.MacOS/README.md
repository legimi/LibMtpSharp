# LibMtpSharp.Probe.MacOS

Stage-1 probe of MTP behaviour on Kindle devices (Redmine #45333, Task 2).

## Run

1. Connect a Kindle in MTP mode and close anything that grabs USB (Legimi for Kindle, Calibre, Android File Transfer).
2. `dotnet run --project test/LibMtpSharp.Probe.MacOS` (use an x86_64 or arm64 dotnet to test each architecture).
3. libmtp.9.dylib is looked up in: `$LIBMTP_PATH`, the output directory, `/opt/homebrew/lib`, `/usr/local/lib`.
   Its dependencies (libusb, libiconv) must resolve too; Homebrew's `brew install libmtp` is the easiest source.
4. Paste the block between `==== SUMMARY` markers into the #45333 comment.

## Safety

Real books are only read. All writes (partial write, rename, upload, cancelled upload) go to probe-created files
(`probe-test.azw`, `probe.azw.partial`, `probe.azw`, `probe-throughput.bin`, `probe-cancel.bin`) in `documents`,
which are deleted at the end (the cleanup also removes leftovers by name). The device is deliberately never disposed:
closing it resets USB and the Kindle disappears for ~10 s; the process just exits.

## Cable-pull test

To measure time-to-error of `SendFileFromStream`, unplug the cable during the "5 MB" upload step
(write `ThroughputSize` larger in Program.cs if you need more time) and note the `[ms]` of the failed step.
