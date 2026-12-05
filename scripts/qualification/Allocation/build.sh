#!/usr/bin/env bash
set -euo pipefail
out=$1
mkdir -p "$out"
src="$out/runtime"
revision=a3788b71495457354b64ca8040b6ded5ff6ca4f9 # dotnet/runtime v10.0.15
if [[ ! -d "$src/.git" ]]; then
    git init -q "$src"
    git -C "$src" remote add origin https://github.com/dotnet/runtime.git
    git -C "$src" sparse-checkout set src/coreclr/{pal/prebuilt/inc,pal/inc,inc} src/tests/profiler/native src/native/minipal
    git -C "$src" fetch --quiet --filter=blob:none --depth=1 origin "$revision"
    git -C "$src" checkout -q --detach FETCH_HEAD
fi
[[ $(git -C "$src" rev-parse HEAD) == "$revision" && -z $(git -C "$src" status --porcelain) ]]
case $(uname -m) in
    x86_64) arch=AMD64 ;;
    aarch64) arch=ARM64 ;;
    *) exit 1 ;;
esac
clr="$src/src/coreclr"
test="$src/src/tests/profiler/native"
clang++ --version > "$out/compiler.txt"
clang++ -std=c++17 -O2 -shared -fPIC -fvisibility=hidden -Wl,-z,defs -pthread \
    -DPLATFORM_UNIX -DPAL_STDCPP_COMPAT -DHOST_64BIT -DTARGET_64BIT -DBIT64 \
    "-DHOST_$arch" "-DTARGET_$arch" -DSOS_INCLUDE -Wno-null-arithmetic \
    -I"$test" -I"$clr/pal/prebuilt/inc" -I"$clr/pal/inc/rt" -I"$clr/pal/inc" -I"$clr/inc" -I"$src/src/native" \
    "$(dirname "$0")/counter.cpp" "$test/profiler.cpp" "$test/guids.cpp" -o "$out/counter.so"
sha256sum "$out/counter.so" > "$out/counter.sha256"
