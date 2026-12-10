#!/bin/bash
# Builds libusb 1.0.30 + libmtp 1.1.23 as universal (x86_64 + arm64) dylibs for macOS 12+.
set -euo pipefail
# Absolute, because the build cds into its work folders and configure needs an absolute --prefix.
ROOT="$(mkdir -p "${1:?usage: build-libmtp.sh <dir>}" && cd "$1" && pwd)"
SRC="$ROOT/src"
OUT="$ROOT/out"
export MACOSX_DEPLOYMENT_TARGET=12.0
SDK="$(xcrun --sdk macosx --show-sdk-path)"
mkdir -p "$SRC"
[ -f "$SRC/libmtp-1.1.23.tar.gz" ] || curl -fsSL -o "$SRC/libmtp-1.1.23.tar.gz" \
  https://github.com/libmtp/libmtp/releases/download/v1.1.23/libmtp-1.1.23.tar.gz
[ -f "$SRC/libusb-1.0.30.tar.bz2" ] || curl -fsSL -o "$SRC/libusb-1.0.30.tar.bz2" \
  https://github.com/libusb/libusb/releases/download/v1.0.30/libusb-1.0.30.tar.bz2
(cd "$SRC" && shasum -a 256 -c <<'SUMS'
74a2b6e8cb4a0304e95b995496ea3ac644c29371649b892b856e22f12a0bdeed  libmtp-1.1.23.tar.gz
fea36f34f9156400209595e300840767ab1a385ede1dc7ee893015aea9c6dbaf  libusb-1.0.30.tar.bz2
SUMS
)
rm -rf "$ROOT/work" "$OUT"
mkdir -p "$ROOT/work" "$OUT/universal"

for ARCH in arm64 x86_64; do
  PREFIX="$OUT/$ARCH"
  W="$ROOT/work/$ARCH"
  mkdir -p "$W" "$PREFIX"
  HOST=$([ "$ARCH" = arm64 ] && echo aarch64-apple-darwin || echo x86_64-apple-darwin)
  export CC="clang -arch $ARCH -isysroot $SDK -mmacosx-version-min=12.0"
  export CFLAGS="-O2"
  export LDFLAGS="-arch $ARCH -mmacosx-version-min=12.0"

  tar -xjf "$SRC/libusb-1.0.30.tar.bz2" -C "$W"
  (cd "$W/libusb-1.0.30" && ./configure --host=$HOST --prefix="$PREFIX" --disable-static >"$W/libusb-configure.log" 2>&1 && make -j8 >"$W/libusb-make.log" 2>&1 && make install >"$W/libusb-install.log" 2>&1)

  tar -xzf "$SRC/libmtp-1.1.23.tar.gz" -C "$W"
  (cd "$W/libmtp-1.1.23" && PKG_CONFIG_LIBDIR="$PREFIX/lib/pkgconfig" PKG_CONFIG_PATH="" ./configure --host=$HOST --prefix="$PREFIX" \
      --disable-static --disable-mtpz --without-udev --disable-doxygen \
      >"$W/libmtp-configure.log" 2>&1 && make -j8 -C src >"$W/libmtp-make.log" 2>&1 && make -C src install >"$W/libmtp-install.log" 2>&1)
done

U="$OUT/universal"
lipo -create "$OUT/arm64/lib/libusb-1.0.0.dylib" "$OUT/x86_64/lib/libusb-1.0.0.dylib" -output "$U/libusb-1.0.0.dylib"
lipo -create "$OUT/arm64/lib/libmtp.9.dylib" "$OUT/x86_64/lib/libmtp.9.dylib" -output "$U/libmtp.9.dylib"

install_name_tool -id @loader_path/libusb-1.0.0.dylib "$U/libusb-1.0.0.dylib"
install_name_tool -id @loader_path/libmtp.9.dylib "$U/libmtp.9.dylib"
for ARCH in arm64 x86_64; do
  OLD=$(otool -arch $ARCH -L "$U/libmtp.9.dylib" | awk '/libusb-1.0/ {print $1}')
  install_name_tool -change "$OLD" @loader_path/libusb-1.0.0.dylib "$U/libmtp.9.dylib"
done
codesign --force --sign - "$U/libusb-1.0.0.dylib" "$U/libmtp.9.dylib"
