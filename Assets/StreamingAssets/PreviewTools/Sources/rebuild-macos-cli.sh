#!/bin/sh
# Run in an empty build directory with Xcode command line tools, make and pkg-config.
set -eu
sources=$(cd "$(dirname "$0")" && pwd)
build=$(pwd)
export MACOSX_DEPLOYMENT_TARGET=12.0
: "${CC:=clang -arch arm64}"
export CC
tar xf "$sources/x264-31e19f92.tar.gz"
tar xf "$sources/ffmpeg-8.1.2.tar.xz"
(cd x264-31e19f92f00c7003fa115047ce50978bc98c3a0d &&
 sh configure --host=aarch64-apple-darwin --prefix="$build/x264-install" --enable-static --disable-cli --disable-opencl --disable-asm --bit-depth=8 --chroma-format=420 &&
 make -j6 && make install)
export PKG_CONFIG_PATH="$build/x264-install/lib/pkgconfig"
mkdir -p cli
cd cli
sh ../ffmpeg-8.1.2/configure --arch=aarch64 --target-os=darwin --cc="$CC" "$@" \
 --disable-autodetect --disable-everything --disable-debug --disable-doc --disable-network --disable-ffplay --disable-ffprobe \
 --enable-gpl --enable-libx264 --enable-videotoolbox --enable-static --disable-shared --pkg-config-flags=--static \
 --enable-indev=lavfi --enable-encoder=h264_videotoolbox,libx264,aac,pcm_f32le --enable-muxer=mp4,null,pcm_f32le \
 --enable-demuxer=rawvideo,mov,ogg,wav,flac,mp3,aac,aiff,pcm_f32le,matroska,asf,w64,wv,ape \
 --enable-decoder=h264,rawvideo,wrapped_avframe,vorbis,opus,flac,mp3,mp3float,aac,alac,wavpack,ape,wmav1,wmav2,pcm_u8,pcm_s16le,pcm_s16be,pcm_s24le,pcm_s24be,pcm_s32le,pcm_s32be,pcm_f32le,pcm_f32be,pcm_f64le,adpcm_ima_wav,adpcm_ms \
 --enable-parser=h264,aac,mpegaudio,opus,vorbis,flac --enable-protocol=file,pipe \
 --enable-filter=color,format,scale,vflip,null,anull,aformat,amix,adelay,volume,atrim,aresample --enable-small
make -j6 V=1 ffmpeg
