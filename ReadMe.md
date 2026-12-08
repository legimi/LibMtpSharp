# LibMtpSharp

Legimi fork of [LibMtpSharp](https://github.com/shaosss/libMtpSharp), a .NET wrapper around
[libmtp](https://github.com/libmtp/libmtp). It binds the official libmtp release, without the custom libmtp fork the
original project used.

## Packages

This fork publishes only `LibMtpSharpStandardMacOS` (.NET Standard 2.0, macOS). It contains the managed wrapper only;
the application ships the native libraries itself.
`src/LibMtpSharp` is the original net6 wrapper, kept from upstream but not published.

## Native libraries (macOS)

`native/macos/build-libmtp.sh` builds libusb 1.0.30 and libmtp 1.1.23 as universal (x86_64 + arm64) dylibs:

| Library | Version | Source (sha256) |
|---|---|---|
| libmtp.9.dylib | 1.1.23, `--disable-mtpz` | https://github.com/libmtp/libmtp/releases/download/v1.1.23/libmtp-1.1.23.tar.gz (`74a2b6e8cb4a0304e95b995496ea3ac644c29371649b892b856e22f12a0bdeed`) |
| libusb-1.0.0.dylib | 1.0.30 | https://github.com/libusb/libusb/releases/download/v1.0.30/libusb-1.0.30.tar.bz2 (`fea36f34f9156400209595e300840767ab1a385ede1dc7ee893015aea9c6dbaf`) |

- Both slices target macOS 12.0 and link only system libraries (`/usr/lib/libiconv.2.dylib`, IOKit, CoreFoundation,
  Security, libSystem) besides each other.
- Install names use `@loader_path`, so the two dylibs only have to sit next to each other.
- MTPZ (Zune) is disabled, so libgcrypt, libgpg-error, libintl and a bundled libiconv are not needed. The wrapper works
  without `LIBMTP_Free` and without the MTPZ symbols.

Run `bash native/macos/build-libmtp.sh <dir>`. Missing tarballs are downloaded to `<dir>/src` and their checksums
verified; the dylibs land in `<dir>/out/universal`. Requires Xcode command line tools and `pkg-config` (Homebrew).
Check the result with `lipo -archs` and `otool -L`.

## How to use wrapper?

The documentation is limited for now, but you can use LibMtp library documentation for reference. The documentation will be improved with time.

To get the list of available devices you should create `RawDeviceList`, which implements the `IEnumerable<RawDevice>`. **!Dont forget to dispose it!**

```c#
using (var list = new RawDeviceList())
{
    foreach(var device in list)
        Console.WriteLine(device);
}
````

To connect to device in interest you should create the `OpenedMtpDevice` with corresponding `RawDevice` struct from the list

```c#
using (var list = new RawDeviceList())
{
    var rawDevice = list.First(); //assuming we have at least one device
    var connectedDevice = new OpenedMtpDevice(ref rawDevice, false);
}
```

`OpenedMtpDevice` contains the methods to communicate with device. **! `OpenedMtpDevice` is a disposable object. When you finished communicating with device - you should Dispose the instance. This is equivalent to closing the connection. !**

You can donate through Github or [Paypal](https://www.paypal.com/donate/?hosted_button_id=FFM78JRJCKNS8)
