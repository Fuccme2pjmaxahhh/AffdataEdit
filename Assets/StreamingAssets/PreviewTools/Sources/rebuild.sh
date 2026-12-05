#!/bin/sh
# Run with w64devkit 2.12.0 (x64) sh/make/gcc on PATH, in a writable build directory.
set -eu
sources=$(cd "$(dirname "$0")" && pwd)
build=$(pwd)
export TMPDIR="$build"
tar xf "$sources/ffmpeg-8.1.2.tar.xz"
tar xf "$sources/nv-codec-headers-n13.0.19.0.tar.gz"
tar xf "$sources/x264-31e19f92.tar.gz"
headers="$build/nv-codec-headers-n13.0.19.0"
sed "s|@@PREFIX@@|$headers|g" "$headers/ffnvcodec.pc.in" > "$headers/ffnvcodec.pc"
export PKG_CONFIG_PATH="$headers"
tar xf "$sources/libvpl-2.15.0.tar.gz"
tar xf "$sources/amf-headers-1.4.36.tar.gz"
cmake -G "MinGW Makefiles" -S libvpl-2.15.0 -B vpl-build -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DBUILD_EXAMPLES=OFF -DINSTALL_EXAMPLES=OFF -DCMAKE_INSTALL_PREFIX="$build/vpl"
cmake --build vpl-build -j6
cmake --install vpl-build
# MinGW's C linker also needs the dispatcher's static C++/Windows dependencies.
sed -i 's/^Libs.private:.*/Libs.private: -lstdc++ -lsetupapi -lcfgmgr32 -ladvapi32/' vpl/lib/pkgconfig/vpl.pc
export PKG_CONFIG_PATH="$build/vpl/lib/pkgconfig;$headers"
mkdir -p build-libs build-cli
(cd build-libs && sh ../ffmpeg-8.1.2/configure --target-os=mingw32 --arch=x86_64 --build-suffix=-ae --disable-autodetect --disable-everything --disable-programs --disable-doc --disable-debug --disable-x86asm --disable-static --enable-shared --disable-network --disable-avdevice --disable-avfilter --disable-swresample --disable-swscale --enable-ffnvcodec --enable-nvenc --enable-amf --enable-libvpl --enable-d3d11va --enable-dxva2 --enable-encoder=h264_nvenc,h264_qsv,h264_amf --enable-muxer=mp4 --enable-protocol=file --enable-small --pkg-config-flags=--static --extra-cflags="-I$build/amf-headers" --extra-ldflags="-static-libgcc -static-libstdc++" && make -j6 V=1 'LN_S=cp -f')
(cd x264-31e19f92f00c7003fa115047ce50978bc98c3a0d &&
 sh configure --host=x86_64-w64-mingw32 --prefix="$build/x264-install" --enable-static --disable-cli --disable-opencl --disable-asm --bit-depth=8 --chroma-format=420 &&
 make -j6 && make install)
export PKG_CONFIG_PATH="$build/x264-install/lib/pkgconfig;$build/vpl/lib/pkgconfig;$headers"
(cd build-cli && sh ../ffmpeg-8.1.2/configure --target-os=mingw32 --arch=x86_64 --disable-autodetect --disable-everything --disable-debug --disable-doc --disable-x86asm --disable-network --disable-ffplay --disable-ffprobe --enable-avdevice --enable-indev=lavfi --enable-gpl --enable-libx264 --enable-d3d11va --enable-mediafoundation --enable-ffnvcodec --enable-nvenc --enable-amf --enable-libvpl --enable-dxva2 --pkg-config-flags=--static --extra-cflags="-I$build/amf-headers" --enable-encoder=libx264,h264_mf,h264_nvenc,h264_qsv,h264_amf,aac,pcm_f32le --enable-muxer=mp4,null,pcm_f32le --enable-demuxer=rawvideo,mov,ogg,wav,flac,mp3,aac,aiff,pcm_f32le,matroska,asf,w64,wv,ape --enable-decoder=h264,rawvideo,wrapped_avframe,vorbis,opus,flac,mp3,mp3float,aac,alac,wavpack,ape,wmav1,wmav2,pcm_u8,pcm_s16le,pcm_s16be,pcm_s24le,pcm_s24be,pcm_s32le,pcm_s32be,pcm_f32le,pcm_f32be,pcm_f64le,adpcm_ima_wav,adpcm_ms --enable-parser=h264,aac,mpegaudio,opus,vorbis,flac --enable-protocol=file,pipe --enable-filter=color,format,scale,vflip,null,anull,aformat,amix,adelay,volume,atrim,aresample --enable-small --extra-ldflags=-static && make -j6 V=1 ffmpeg.exe)


tar xf "$sources/encoder-bridge.tar.gz"
gcc -shared -O2 -std=c17 -Wall -Wextra -Werror -s -Iffmpeg-8.1.2 -Ibuild-libs preview_encoder.c -Lbuild-libs/libavformat -Lbuild-libs/libavcodec -Lbuild-libs/libavutil -lavformat-ae -lavcodec-ae -lavutil-ae -static-libgcc -o AffPreviewNvenc.dll
