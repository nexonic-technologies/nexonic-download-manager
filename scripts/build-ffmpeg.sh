#!/usr/bin/env bash
# Builds a small LGPL ffmpeg for bundling with the app. Android: re-packs streamed video into .mp4 (no re-encoding).
# Desktop (mac, windows, linux, native) also converts files for the Converter: the formats people convert between,
# with LAME (MP3), libvpx (VP9/WebM), libwebp and zlib built from pinned sources, plus the computer's own H.264 and
# H.265 encoders (Media Foundation on Windows, VideoToolbox on the Mac). Windows and Linux also get dav1d (AV1 videos
# from sites) and FreeType (text and subtitles drawn on videos). Everything stays LGPL-compatible: no GPL parts, and no
# H.264/H.265 encoder of our own (those come from the computer, or on Linux from the system's ffmpeg).
#   scripts/build-ffmpeg.sh mac      OUT_DIR   # universal (Apple silicon + Intel), run on a Mac
#   scripts/build-ffmpeg.sh windows  OUT_DIR   # 64-bit .exe, cross-built on Linux with mingw-w64
#   scripts/build-ffmpeg.sh linux    OUT_DIR   # this Linux machine's processor, linked statically (runs on any distribution)
#   scripts/build-ffmpeg.sh native   OUT_DIR   # this machine (for testing)
#   scripts/build-ffmpeg.sh android-arm64|android-arm|android-x64 OUT_DIR   # with the Android NDK; writes libffmpeg.so and
#     libffprobe.so (Android runs programs only from the app's library folder, so they are named and packed as libraries)
set -euo pipefail
TARGET="$1"
OUT="$(mkdir -p "$2" && cd "$2" && pwd)"
HERE="$(cd "$(dirname "$0")" && pwd)"
VERSION=n7.1
FFMPEG_COMMIT=b08d7969c550a804a59511c7b83f2dd8cc0499b8   # the n7.1 tag; a moved tag stops the build
WORK="$(mktemp -d)"
if [ -n "${FFMPEG_SRC:-}" ]; then cp -R "$FFMPEG_SRC" "$WORK/src"; else
  git clone -q --depth 1 --branch "$VERSION" https://github.com/FFmpeg/FFmpeg.git "$WORK/src"
  [ "$(git -C "$WORK/src" rev-parse HEAD)" = "$FFMPEG_COMMIT" ] || { echo "FFmpeg $VERSION is not the expected commit" >&2; exit 1; }
fi

COMMON=(
  --disable-everything --disable-autodetect --disable-network --disable-doc --disable-debug
  --disable-ffplay --enable-small --disable-shared --enable-static
  --enable-protocol=file --enable-protocol=pipe
  --enable-demuxer=mpegts,mov,aac,mp3,h264,hevc,matroska,ogg,flv,wav
  --enable-muxer=mp4,mov,ipod,matroska,webm,mp3,adts,ogg,opus
  --enable-parser=h264,hevc,aac,aac_latm,mpegaudio,ac3,av1,vp8,vp9,opus,vorbis
  --enable-decoder=h264,hevc,aac,aac_latm,mp3,ac3,eac3,opus,vorbis,vp8,vp9
  # Chapters, tags and subtitles go into the file (yt-dlp's --embed-chapters reads an ffmetadata file; --embed-subs
  # turns WebVTT/SRT/ASS into mov_text for .mp4 and copies them into .mkv/.webm). Text formats only: a few hundred KB.
  --enable-demuxer=ffmetadata,webvtt,srt,ass --enable-muxer=ffmetadata,webvtt,srt,ass
  --enable-decoder=webvtt,subrip,ass,ssa,movtext --enable-encoder=movtext,webvtt,subrip,ass,ssa
  --enable-bsf=aac_adtstoasc,h264_mp4toannexb,hevc_mp4toannexb,extract_extradata,dump_extradata,vp9_superframe,av1_frame_merge
)

# FFmpeg's hand-written x86 code makes converting about three times as fast. It needs nasm; without it the plain C
# version is built (slower, same result).
# All of it or none: with only the nasm half off (up to 0.44), every resized video came out as stripes
# (scripts/check-ffmpeg-picture.py looks for that in the finished apps).
X86=(--disable-x86asm --disable-inline-asm)
if command -v nasm >/dev/null; then X86=(--enable-x86asm); fi
# For this computer's own processor: on ARM these switches would ask for x86 code (or drop ARM's); its fast code is always on.
case "$(uname -m)" in x86_64|amd64) OWN=("${X86[@]}") ;; *) OWN=(--enable-asm) ;; esac

JOBS="$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 4)"

build() { # $1 = folder, rest = extra configure flags
  local dir="$WORK/$1"; shift
  mkdir -p "$dir" && cd "$dir"
  "$WORK/src/configure" "${COMMON[@]}" "$@" >/dev/null
  make -j"$JOBS" >/dev/null
  one_program
}

# ffmpeg and ffprobe hold the same libraries, so two finished programs are nearly the same megabytes twice. Here ffprobe's
# own few files are compiled once more under other names and linked into ffmpeg; "ffprobe" is then a tiny program that
# starts the ffmpeg next to it as ffprobe (scripts/ffmpeg/). FFmpeg's source is not changed.
# In the build folder: ffmpeg becomes the program that is both, ffprobe the tiny one.
one_program() {
  local mak=ffbuild/config.mak probe=(fftools/ffprobe.o fftools/cmdutils.o fftools/opt_common.o) names o
  value() { sed -n "s/^$1=//p" "$mak" | head -1; }
  local cc nm exe flags link
  cc="$(value CC)"; nm="$(value NM_CMD | sed 's/ -.*//')"; exe="$(value EXESUF)"; flags="$(value CFLAGS)"; link="$(value LDFLAGS) $(value LDEXEFLAGS)"
  # Every name those files define gets a prefix in the second copy (Apple's tools show names with a leading "_").
  names="$(for o in "${probe[@]}"; do $nm "$o" | awk 'NF==3 && $2 ~ /^[TDBRSC]$/ {print $3}'; done | sort -u)"
  if grep -qx _main <<<"$names"; then names="$(sed 's/^_//' <<<"$names")"; fi
  names="$(grep -E '^[A-Za-z_][A-Za-z0-9_]*$' <<<"$names")"
  grep -qx main <<<"$names" || { echo "ffprobe's own code was not found" >&2; exit 1; }
  mkdir -p both keep && cp "${probe[@]}" keep/ && rm "${probe[@]}"
  make "${probe[@]}" ECFLAGS="-Wno-missing-prototypes $(sed 's/.*/-D&=nxp_&/' <<<"$names" | tr '\n' ' ')" >/dev/null
  mv "${probe[@]}" both/ && cp keep/*.o fftools/
  rm fftools/ffmpeg.o && make fftools/ffmpeg.o ECFLAGS="-Wno-missing-prototypes -Dmain=nxf_main" >/dev/null
  if [ "$exe" = .exe ]; then  # FFmpeg's headers undo a "main" given as an option on Windows: renamed in the finished files
    o="$(value STRIP | sed 's/strip$/objcopy/')"
    "$o" --redefine-sym main=nxf_main fftools/ffmpeg.o
    "$o" --redefine-sym main=nxp_main both/ffprobe.o
  fi
  # shellcheck disable=SC2086  # flag lists
  $cc $flags -c "$HERE/ffmpeg/both.c" -o both/both.o
  printf 'LDEXEFLAGS += both/both.o both/ffprobe.o both/cmdutils.o both/opt_common.o\n' >> "$mak"
  rm -f "ffmpeg_g$exe" "ffmpeg$exe" "ffprobe_g$exe" "ffprobe$exe"
  make "ffmpeg$exe" >/dev/null
  # shellcheck disable=SC2086
  $cc $flags -Os "$HERE/ffmpeg/ffprobe.c" $link -o "ffprobe$exe"
  $(value STRIP) "ffprobe$exe"
}

# ---- Converter (desktop only) ----

# What the Converter reads and writes. Decoders for the common older formats too (AVI, WMV, MPEG-1/2), so a download in
# any of them can be converted.
CONVERT=(
  --enable-zlib --enable-libmp3lame --enable-libvpx --enable-libwebp
  --enable-demuxer=avi,asf,flac,mpegps,mpegvideo,image2,gif,ico,aiff,ac3,eac3,concat,image_png_pipe,image_jpeg_pipe,image_bmp_pipe,image_webp_pipe,image_tiff_pipe
  --enable-muxer=gif,image2,wav,flac,ico,webp,avi,asf,tgp,flv,aiff,ac3
  --enable-demuxer=rawvideo --enable-decoder=rawvideo  # pictures inside PDFs, for "Make smaller" (windows/Core/Shrink.cs)
  --enable-decoder=mpeg4,msmpeg4v1,msmpeg4v2,msmpeg4v3,wmv1,wmv2,wmv3,vc1,mpeg1video,mpeg2video,h263,mjpeg,png,bmp,gif,webp,tiff,theora
  --enable-decoder=flac,alac,mp1,mp2,wmav1,wmav2,pcm_s16le,pcm_s24le,pcm_s32le,pcm_f32le,pcm_u8,pcm_s16be,pcm_mulaw,pcm_alaw,adpcm_ms,adpcm_ima_wav
  --enable-encoder=aac,flac,pcm_s16le,opus,vorbis,libmp3lame,libvpx_vp9,mpeg4,mjpeg,png,bmp,gif,libwebp
  --enable-encoder=wmv2,wmav2,flv,tiff,pcm_s16be,ac3
  # Older and less common videos and sounds inside the formats above: Flash video, camera and editing files, phone sound
  # (3GP), DVD and Blu-ray sound, 24-bit AIFF, WMA Pro.
  --enable-decoder=flv,vp6,vp6a,vp6f,prores,dvvideo,cinepak,msvideo1,svq3,amrnb,amrwb,dca,truehd,mlp,wmapro,wmalossless,nellymoser,speex
  --enable-decoder=pcm_s24be,pcm_s32be,pcm_f32be,pcm_f64le,pcm_f64be,pcm_s8,pcm_bluray,pcm_dvd,adpcm_swf,adpcm_ima_qt,dvbsub,pgssub
  --enable-parser=mpeg4video,mpegvideo,mjpeg,png,bmp,gif,webp,flac,vc1,h263,dca,mlp,amr
  --enable-filter=scale,format,aformat,aresample,transpose,hflip,vflip,fps,split,palettegen,paletteuse,trim,atrim,setpts,asetpts,concat,null,anull,copy,acopy,pad,setsar
  --enable-filter=crop,overlay,volume,loudnorm,atempo,fade,afade,yadif,colorchannelmixer,aformat,pan
)

LAME_SHA256=ddfe36cab873794038ae2c1210557ad34857a4b6bdc515785d1da9e175b1da1e   # LAME 3.100, as released
VPX_TAG=v1.16.0;  VPX_COMMIT=1024874c5919305883187e2953de8fcb4c3d7fa6
WEBP_TAG=v1.5.0;  WEBP_COMMIT=a4d7a715337ded4451fec90ff8ce79728e04126c
ZLIB_TAG=v1.3.1;  ZLIB_COMMIT=51b7f2abdade71cd9bb0e7a373ef2610ec6f9daf
DAV1D_TAG=1.5.5;  DAV1D_COMMIT=6c7bee685677fd997a431302be4fea8ea4017606
FT_TAG=VER-2-14-3; FT_COMMIT=0a0221a1347e2f1e07c395263540026e9a0aa7c7
HB_TAG=12.3.2;    HB_COMMIT=b42511e071162fe76102f613a6ccc009726c99af
OPUS_TAG=v1.5.2;  OPUS_COMMIT=ddbe48383984d56acd9e1ab6a090c54ca6b735a6
# Android: sound conversion (Converter, and Sound-only downloads as MP3/Opus/FLAC) and GIFs. Video to MP4 uses the
# phone's own encoders through Android, not ffmpeg.
ANDROID_CONVERT=(
  --enable-libmp3lame --enable-libopus
  --enable-encoder=libmp3lame,libopus,aac,flac,pcm_s16le,pcm_s16be,vorbis,opus,gif,png,mjpeg,ac3,wmav2
  --enable-decoder=flac,alac,pcm_s16le,pcm_s24le,pcm_f32le,pcm_s16be,mp2,wmav2,amrnb,amrwb,mpeg4,h263,mjpeg,png,gif,theora,av1
  --enable-demuxer=flac,aiff,avi,asf,amr,gif,image2,concat
  --enable-muxer=wav,flac,aiff,ac3,asf,gif,image2,ipod
  --enable-parser=flac,mpeg4video,png,gif,mjpeg
  --enable-filter=scale,format,aformat,aresample,fps,split,palettegen,paletteuse,trim,atrim,setpts,asetpts,null,anull,volume,loudnorm,atempo,afade,transpose,hflip,vflip,crop,copy,acopy
)
# Windows and Linux only (the Mac app converts with its own tools).
MORE=(--enable-libdav1d --enable-decoder=libdav1d --enable-libfreetype --enable-libharfbuzz --enable-filter=drawtext)

sha256() { if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }

# Downloads the libraries once, each checked against a fixed hash or commit.
fetch_deps() {
  [ -d "$WORK/dl" ] && return
  mkdir -p "$WORK/dl" && cd "$WORK/dl"
  for url in https://downloads.sourceforge.net/project/lame/lame/3.100/lame-3.100.tar.gz \
             https://archive.ubuntu.com/ubuntu/pool/main/l/lame/lame_3.100.orig.tar.gz; do
    if curl -fsSL --retry 3 -o lame.tar.gz "$url" && [ "$(sha256 lame.tar.gz)" = "$LAME_SHA256" ]; then break; fi
    rm -f lame.tar.gz
  done
  [ -f lame.tar.gz ] || { echo "Could not download LAME 3.100 with the expected hash" >&2; exit 1; }
  pinned() { # url tag folder commit
    git clone -q --depth 1 --branch "$2" "$1" "$3"
    [ "$(git -C "$3" rev-parse HEAD)" = "$4" ] || { echo "$3 $2 is not the expected commit" >&2; exit 1; }
  }
  pinned https://github.com/webmproject/libvpx.git "$VPX_TAG" libvpx "$VPX_COMMIT"
  pinned https://github.com/webmproject/libwebp.git "$WEBP_TAG" libwebp "$WEBP_COMMIT"
  pinned https://github.com/madler/zlib.git "$ZLIB_TAG" zlib "$ZLIB_COMMIT"
  pinned https://github.com/videolan/dav1d.git "$DAV1D_TAG" dav1d "$DAV1D_COMMIT"
  pinned https://github.com/freetype/freetype.git "$FT_TAG" freetype "$FT_COMMIT"
  pinned https://github.com/harfbuzz/harfbuzz.git "$HB_TAG" harfbuzz "$HB_COMMIT"
}

# Builds the libraries into $WORK/deps-NAME (static). $1 NAME, $2 kind: native | linux | windows | mac-arm64 | mac-x86_64
DEPS=""
build_deps() {
  fetch_deps
  local name="$1" kind="$2" src="$WORK/depsrc-$1"
  DEPS="$WORK/deps-$1"
  rm -rf "$src" && mkdir -p "$src" "$DEPS" && cp -R "$WORK/dl/." "$src/"
  local cc="cc" host=() cflags="-O2" vpx=() cmake=()
  case "$kind" in
    windows) cc=x86_64-w64-mingw32-gcc; host=(--host=x86_64-w64-mingw32); vpx=(--target=x86_64-win64-gcc)
             cmake=(-DCMAKE_SYSTEM_NAME=Windows -DCMAKE_C_COMPILER=x86_64-w64-mingw32-gcc -DCMAKE_RC_COMPILER=x86_64-w64-mingw32-windres) ;;
    mac-arm64) cc="clang -arch arm64"; host=(--host=aarch64-apple-darwin); cflags="-O2 -arch arm64 -mmacosx-version-min=13.0"
               vpx=(--target=arm64-darwin20-gcc --extra-cflags=-mmacosx-version-min=13.0)
               cmake=(-DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=13.0) ;;
    mac-x86_64) cc="clang -arch x86_64"; host=(--host=x86_64-apple-darwin); cflags="-O2 -arch x86_64 -mmacosx-version-min=13.0"
                vpx=(--target=x86_64-darwin20-gcc --extra-cflags=-mmacosx-version-min=13.0)
                cmake=(-DCMAKE_OSX_ARCHITECTURES=x86_64 -DCMAKE_OSX_DEPLOYMENT_TARGET=13.0) ;;
  esac
  # libvpx's fast x86 code needs nasm; without it the plain C version is used (slower VP9 encoding, same result).
  if [[ "$kind" != mac-arm64 ]] && [[ "$(uname -m)" == x86_64 || "$kind" == windows || "$kind" == mac-x86_64 ]] && ! command -v nasm >/dev/null; then
    echo "nasm not found: libvpx is built without its x86 optimisations" >&2
    vpx=(--target=generic-gnu "${vpx[@]:1}")
  fi
  ( cd "$src" && tar xzf lame.tar.gz && cd lame-3.100 \
    && CC="$cc" CFLAGS="$cflags" ./configure "${host[@]}" --prefix="$DEPS" --disable-shared --enable-static \
         --disable-frontend --disable-decoder --disable-gtktest >/dev/null \
    && make -j"$JOBS" >/dev/null && make install >/dev/null )
  if [ "$kind" = windows ]; then
    ( cd "$src/zlib" && make -f win32/Makefile.gcc PREFIX=x86_64-w64-mingw32- -j"$JOBS" libz.a >/dev/null \
      && mkdir -p "$DEPS/lib" "$DEPS/include" && cp libz.a "$DEPS/lib/" && cp zlib.h zconf.h "$DEPS/include/" )
  else
    ( cd "$src/zlib" && CC="$cc" CFLAGS="$cflags" ./configure --static --prefix="$DEPS" >/dev/null \
      && make -j"$JOBS" >/dev/null && make install >/dev/null )
  fi
  ( cd "$src/libvpx" && CROSS=$([ "$kind" = windows ] && echo x86_64-w64-mingw32- || true) ./configure "${vpx[@]}" \
      --prefix="$DEPS" --disable-shared --enable-static --enable-pic --disable-examples --disable-tools --disable-docs \
      --disable-unit-tests --disable-vp8 --disable-vp9-decoder --enable-vp9-encoder >/dev/null \
    && make -j"$JOBS" >/dev/null && make install >/dev/null )
  ( cd "$src/libwebp" && cmake -S . -B out -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$DEPS" -DBUILD_SHARED_LIBS=OFF \
      -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DWEBP_BUILD_ANIM_UTILS=OFF -DWEBP_BUILD_CWEBP=OFF -DWEBP_BUILD_DWEBP=OFF \
      -DWEBP_BUILD_GIF2WEBP=OFF -DWEBP_BUILD_IMG2WEBP=OFF -DWEBP_BUILD_VWEBP=OFF -DWEBP_BUILD_WEBPINFO=OFF \
      -DWEBP_BUILD_WEBPMUX=OFF -DWEBP_BUILD_EXTRAS=OFF -DWEBP_USE_THREAD=ON -DCMAKE_INSTALL_LIBDIR=lib "${cmake[@]}" >/dev/null \
    && cmake --build out -j"$JOBS" >/dev/null && cmake --install out >/dev/null )
  case "$kind" in mac-*) ;; *) build_more "$kind" "$src" ;; esac
  export PKG_CONFIG_LIBDIR="$DEPS/lib/pkgconfig"
}

# dav1d (AV1 decoding, BSD 2-Clause), FreeType (fonts, FreeType License) and HarfBuzz (text shaping, MIT; ffmpeg's
# text filter needs both) for Windows and Linux.
build_more() {
  local kind="$1" src="$2" cross=() cmake=()
  if [ "$kind" = windows ]; then
    printf '[binaries]\nc = %s\ncpp = %s\nar = %s\nstrip = %s\nwindres = %s\npkg-config = %s\n[host_machine]\nsystem = %s\ncpu_family = %s\ncpu = %s\nendian = %s\n' \
      "'x86_64-w64-mingw32-gcc'" "'x86_64-w64-mingw32-g++'" "'x86_64-w64-mingw32-ar'" "'x86_64-w64-mingw32-strip'" "'x86_64-w64-mingw32-windres'" "'pkg-config'" \
      "'windows'" "'x86_64'" "'x86_64'" "'little'" > "$src/mingw.txt"
    cross=(--cross-file "$src/mingw.txt")
    cmake=(-DCMAKE_SYSTEM_NAME=Windows -DCMAKE_C_COMPILER=x86_64-w64-mingw32-gcc -DCMAKE_RC_COMPILER=x86_64-w64-mingw32-windres)
  fi
  # Without nasm, dav1d's fast x86 code is left out (slower AV1 decoding, same result).
  local asm=true
  if [[ "$(uname -m)" == x86_64 || "$kind" == windows ]] && ! command -v nasm >/dev/null; then asm=false; fi
  ( cd "$src/dav1d" && meson setup out "${cross[@]}" --prefix="$DEPS" --libdir=lib --buildtype=release --default-library=static \
      -Denable_tools=false -Denable_tests=false -Denable_examples=false -Denable_asm=$asm >/dev/null \
    && ninja -C out >/dev/null && ninja -C out install >/dev/null )
  ( cd "$src/freetype" && cmake -S . -B out -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$DEPS" -DBUILD_SHARED_LIBS=OFF \
      -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DFT_DISABLE_ZLIB=TRUE -DFT_DISABLE_BZIP2=TRUE -DFT_DISABLE_PNG=TRUE \
      -DFT_DISABLE_HARFBUZZ=TRUE -DFT_DISABLE_BROTLI=TRUE -DCMAKE_INSTALL_LIBDIR=lib "${cmake[@]}" >/dev/null \
    && cmake --build out -j"$JOBS" >/dev/null && cmake --install out >/dev/null )
  ( cd "$src/harfbuzz" && PKG_CONFIG_LIBDIR="$DEPS/lib/pkgconfig" meson setup out "${cross[@]}" --prefix="$DEPS" --libdir=lib \
      --buildtype=release --default-library=static -Dfreetype=enabled -Dglib=disabled -Dgobject=disabled -Dcairo=disabled \
      -Dicu=disabled -Dchafa=disabled -Dtests=disabled -Ddocs=disabled -Dutilities=disabled -Dintrospection=disabled >/dev/null \
    && ninja -C out >/dev/null && ninja -C out install >/dev/null )
}

# The configure flags that link the libraries just built.
deps_flags() {
  echo --pkg-config=pkg-config --pkg-config-flags=--static "--extra-cflags=-I$DEPS/include" "--extra-ldflags=-L$DEPS/lib"
}

case "$TARGET" in
  mac)
    MAC=(--enable-videotoolbox --enable-audiotoolbox --enable-encoder=h264_videotoolbox,hevc_videotoolbox,aac_at)
    build_deps arm64 mac-arm64
    build arm64 --arch=aarch64 --enable-cross-compile --target-os=darwin --cc="clang -arch arm64" "${CONVERT[@]}" "${MAC[@]}" \
      --pkg-config=pkg-config --pkg-config-flags=--static \
      --extra-cflags="-mmacosx-version-min=13.0 -I$DEPS/include" --extra-ldflags="-mmacosx-version-min=13.0 -L$DEPS/lib"
    build_deps x86_64 mac-x86_64
    build x86_64 --arch=x86_64 --enable-cross-compile --target-os=darwin --cc="clang -arch x86_64" "${X86[@]}" "${CONVERT[@]}" "${MAC[@]}" \
      --pkg-config=pkg-config --pkg-config-flags=--static \
      --extra-cflags="-mmacosx-version-min=13.0 -I$DEPS/include" --extra-ldflags="-mmacosx-version-min=13.0 -L$DEPS/lib"
    lipo -create "$WORK/arm64/ffmpeg" "$WORK/x86_64/ffmpeg" -output "$OUT/ffmpeg"
    lipo -create "$WORK/arm64/ffprobe" "$WORK/x86_64/ffprobe" -output "$OUT/ffprobe"
    ;;
  windows)
    build_deps win windows
    build win --arch=x86_64 --target-os=mingw32 --cross-prefix=x86_64-w64-mingw32- --enable-cross-compile \
      "${X86[@]}" "${CONVERT[@]}" "${MORE[@]}" --enable-mediafoundation --enable-encoder=h264_mf,hevc_mf \
      --pkg-config=pkg-config --pkg-config-flags=--static --extra-cflags="-I$DEPS/include" --extra-ldflags="-static -L$DEPS/lib"
    cp "$WORK/win/ffmpeg.exe" "$WORK/win/ffprobe.exe" "$OUT/"
    ;;
  linux)
    build_deps linux linux
    build linux "${OWN[@]}" "${CONVERT[@]}" "${MORE[@]}" --pkg-config=pkg-config --pkg-config-flags=--static \
      --extra-cflags="-I$DEPS/include" --extra-ldflags="-static -L$DEPS/lib"
    cp "$WORK/linux/ffmpeg" "$WORK/linux/ffprobe" "$OUT/"
    strip "$OUT/ffmpeg" "$OUT/ffprobe" 2>/dev/null || true
    ;;
  android-arm64|android-arm|android-x64)
    ndk="${ANDROID_NDK_HOME:-${ANDROID_NDK_ROOT:-${ANDROID_NDK_LATEST_HOME:-}}}"
    tc="$(ls -d "$ndk"/toolchains/llvm/prebuilt/*/bin 2>/dev/null | head -1)"
    [ -x "$tc/llvm-ar" ] || { echo "The Android NDK is required (ANDROID_NDK_HOME)" >&2; exit 1; }
    case "$TARGET" in
      android-arm64) cc=aarch64-linux-android29-clang; arch=(--arch=aarch64); host=aarch64-linux-android; abi=arm64-v8a ;;
      android-arm)   cc=armv7a-linux-androideabi29-clang; arch=(--arch=arm --cpu=armv7-a --disable-asm); host=arm-linux-androideabi; abi=armeabi-v7a ;;
      android-x64)   cc=x86_64-linux-android29-clang; arch=(--arch=x86_64 --disable-x86asm --disable-inline-asm); host=x86_64-linux-android; abi=x86_64 ;;
    esac
    # LAME (MP3) and libopus, pinned like the desktop libraries, built as static PIC libraries for this phone type.
    fetch_deps
    DEPS="$WORK/deps-android"; src="$WORK/depsrc-android"
    rm -rf "$src" && mkdir -p "$src" "$DEPS" && cp -R "$WORK/dl/." "$src/"
    git clone -q --depth 1 --branch "$OPUS_TAG" https://github.com/xiph/opus.git "$src/opus"
    [ "$(git -C "$src/opus" rev-parse HEAD)" = "$OPUS_COMMIT" ] || { echo "opus $OPUS_TAG is not the expected commit" >&2; exit 1; }
    ( cd "$src" && tar xzf lame.tar.gz && cd lame-3.100 \
      && CC="$tc/$cc" AR="$tc/llvm-ar" RANLIB="$tc/llvm-ranlib" CFLAGS="-O2 -fPIC" ./configure --host="$host" --prefix="$DEPS" \
           --disable-shared --enable-static --disable-frontend --disable-decoder --disable-gtktest >/dev/null \
      && make -j"$JOBS" >/dev/null && make install >/dev/null )
    ( cd "$src/opus" && cmake -S . -B out -DCMAKE_TOOLCHAIN_FILE="$ndk/build/cmake/android.toolchain.cmake" -DANDROID_ABI="$abi" \
        -DANDROID_PLATFORM=29 -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$DEPS" -DCMAKE_INSTALL_LIBDIR=lib -DBUILD_SHARED_LIBS=OFF \
        -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DOPUS_BUILD_PROGRAMS=OFF -DOPUS_BUILD_TESTING=OFF >/dev/null \
      && cmake --build out -j"$JOBS" >/dev/null && cmake --install out >/dev/null )
    export PKG_CONFIG_LIBDIR="$DEPS/lib/pkgconfig"
    # Linked against the system C library only (no other shared libraries), as a position-independent program.
    build android "${arch[@]}" --enable-cross-compile --target-os=android --cc="$tc/$cc" --cxx="$tc/$cc++" \
      --nm="$tc/llvm-nm" --ar="$tc/llvm-ar" --ranlib="$tc/llvm-ranlib" --strip="$tc/llvm-strip" --enable-pic \
      "${ANDROID_CONVERT[@]}" --pkg-config=pkg-config --pkg-config-flags=--static \
      --extra-cflags="-I$DEPS/include" --extra-ldflags="-pie -Wl,-z,max-page-size=16384 -L$DEPS/lib"
    "$tc/llvm-strip" --strip-all -o "$OUT/libffmpeg.so" "$WORK/android/ffmpeg"
    "$tc/llvm-strip" --strip-all -o "$OUT/libffprobe.so" "$WORK/android/ffprobe"
    ;;
  native)
    build_deps native native
    build native "${OWN[@]}" "${CONVERT[@]}" "${MORE[@]}" $(deps_flags)
    cp "$WORK/native/ffmpeg" "$WORK/native/ffprobe" "$OUT/"
    ;;
  *) echo "usage: $0 mac|windows|linux|native|android-arm64|android-arm|android-x64 OUT_DIR" >&2; exit 2 ;;
esac

cat > "$OUT/NOTICE-video-tools-1.txt" <<TXT
This app includes ffmpeg and ffprobe ($VERSION), used to re-pack downloaded video and, on desktop, to convert files.
ffmpeg is licensed under the GNU Lesser General Public License, version 2.1 or later.
Source: https://github.com/FFmpeg/FFmpeg/tree/$VERSION
It is built from that source, unmodified, by scripts/build-ffmpeg.sh in https://github.com/nexonic-technologies/nexonic-download-manager
License text: https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html (full text below)

TXT
cat "$WORK/src/COPYING.LGPLv2.1" >> "$OUT/NOTICE-video-tools-1.txt"  # the license travels with the program
if [ -d "$WORK/dl" ]; then  # desktop: the libraries linked in for the Converter, with their licenses
  {
    printf '\n\n==== Libraries linked into ffmpeg for converting ====\n'
    printf '\nLAME 3.100 (MP3 encoding), GNU LGPL 2 or later: https://lame.sourceforge.io\n\n'; tar xzOf "$WORK/dl/lame.tar.gz" lame-3.100/COPYING
    if [[ "$TARGET" != android-* ]]; then
      printf '\nlibvpx %s (VP9 encoding), BSD 3-Clause: https://github.com/webmproject/libvpx\n\n' "$VPX_TAG"; cat "$WORK/dl/libvpx/LICENSE"
      printf '\nlibwebp %s (WebP pictures), BSD 3-Clause: https://github.com/webmproject/libwebp\n\n' "$WEBP_TAG"; cat "$WORK/dl/libwebp/COPYING"
      printf '\nzlib %s (PNG pictures), zlib License: https://github.com/madler/zlib\n\n' "$ZLIB_TAG"; cat "$WORK/dl/zlib/LICENSE"
    fi
    if [[ "$TARGET" == android-* ]]; then
      printf '\nlibopus %s (Opus sound), BSD 3-Clause: https://opus-codec.org\n\n' "$OPUS_TAG"; cat "$WORK/depsrc-android/opus/COPYING"
    elif [ "$TARGET" != mac ]; then
      printf '\ndav1d %s (AV1 videos), BSD 2-Clause: https://code.videolan.org/videolan/dav1d\n\n' "$DAV1D_TAG"; cat "$WORK/dl/dav1d/COPYING"
      printf '\nFreeType %s (text on videos), FreeType License: https://freetype.org\n\n' "$FT_TAG"; cat "$WORK/dl/freetype/docs/FTL.TXT"
      printf '\nHarfBuzz %s (text on videos), MIT License: https://github.com/harfbuzz/harfbuzz\n\n' "$HB_TAG"; cat "$WORK/dl/harfbuzz/COPYING"
    fi
  } >> "$OUT/NOTICE-video-tools-1.txt"
fi
rm -rf "$WORK"
echo "Built ffmpeg for $TARGET in $OUT"
