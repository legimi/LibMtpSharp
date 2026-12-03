# LibMtpSharp.Probe.MacOS

Stage-1 probe of MTP behaviour on Kindle devices (Redmine #45333, Task 2).

## Run

1. Connect a Kindle in MTP mode and close anything that grabs USB (Legimi for Kindle, Calibre, Android File Transfer).
2. `dotnet run --project test/LibMtpSharp.Probe.MacOS` (use an x86_64 or arm64 dotnet to test each architecture).
3. Set `LIBMTP_PATH` to the libmtp.9.dylib that the app actually ships (x86_64: 1.1.19, arm64: 1.1.23), otherwise the
   results say nothing about the app. Find it inside a built Legimi .app bundle
   (`Contents/MonoBundle/libmtp.9.dylib` or `Contents/Resources/`) or in the native package in the NuGet cache
   (`~/.nuget/packages`). Its dependencies (libusb, libiconv) are `@executable_path/../Resources/...`, so copy the dylibs
   together or run with the app's layout. Lookup order: `$LIBMTP_PATH`, output directory, `/opt/homebrew/lib`,
   `/usr/local/lib`. Homebrew is only a fallback: the summary then carries `FALLBACK, NOT the app's libmtp`, and such
   results must be marked as such in Redmine. The summary records the loaded path (`libmtp=`); check the version with
   `strings <dylib> | grep -i 'libmtp.*1\.1'` and note it next to the results.
4. Paste the block between `==== SUMMARY` markers into the #45333 comment.

## Safety

Real books are only read. All writes (partial write, rename, upload, cancelled upload) go to probe-created files
(`probe-test.azw`, `probe.azw.partial`, `probe.azw`, `probe-throughput.bin`, `probe-cancel.bin`) in `documents`,
which are deleted at the end (the cleanup also removes leftovers by name). The device is deliberately never disposed:
closing it resets USB and the Kindle disappears for ~10 s; the process just exits.

## Cable-pull test

To measure time-to-error of `SendFileFromStream`, unplug the cable during the "5 MB" upload step
(write `ThroughputSize` larger in Program.cs if you need more time) and note the `[ms]` of the failed step.
