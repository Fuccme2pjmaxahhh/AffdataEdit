#!/bin/sh
set -eu
sources=$(cd "$(dirname "$0")" && pwd)
build=$(pwd)
tar xf "$sources/ffmpeg-8.1.2.tar.xz"
tar xf "$sources/encoder-bridge.tar.gz"
mkdir -p mac-build
cd mac-build
export MACOSX_DEPLOYMENT_TARGET=12.0
"$build/ffmpeg-8.1.2/configure" --arch=aarch64 --target-os=darwin --cc="clang -arch arm64" --disable-autodetect --disable-everything --disable-programs --disable-doc --disable-debug --disable-asm --disable-network --disable-avdevice --disable-avfilter --disable-swresample --disable-swscale --enable-pic --enable-static --disable-shared --enable-videotoolbox --enable-encoder=h264_videotoolbox --enable-muxer=mp4 --enable-protocol=file --enable-small
make -j6
clang -arch arm64 -dynamiclib -O2 -std=c17 -Wall -Wextra -Werror -I"$build/ffmpeg-8.1.2" -I. "$build/preview_encoder.c" libavformat/libavformat.a libavcodec/libavcodec.a libavutil/libavutil.a -framework VideoToolbox -framework CoreMedia -framework CoreVideo -framework CoreFoundation -framework CoreServices -framework Foundation -framework Security -lc -lm -Wl,-install_name,@rpath/libAffPreviewVideoToolbox.dylib -o "$build/libAffPreviewVideoToolbox.dylib"
codesign --force --sign - "$build/libAffPreviewVideoToolbox.dylib"
