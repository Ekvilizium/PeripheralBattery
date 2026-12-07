# HeadsetControl 4.3.0

This directory contains the unmodified Windows x86-64 release of HeadsetControl by Denis Arnst and contributors. HeadsetControl is distributed under GNU GPL version 3. See `LICENSE`.

- [Official HeadsetControl 4.3.0 release](https://github.com/Sapd/HeadsetControl/releases/tag/4.3.0)
- [Source and build workflow at the 4.3.0 tag](https://github.com/Sapd/HeadsetControl/tree/4.3.0)
- Release executable SHA-256 `e371da043710ddb8fc70af77f2ccad1cd03f8c6f49ba423e08764ad7a94a3c40`

The `source` directory contains the upstream HeadsetControl source archive and the exact sources of the statically linked HIDAPI 0.15.0 and getopt-win 2.42.0 dependencies. Their licenses are included in their source archives. The vcpkg port metadata and the static-output patch used in the Windows build are also included.

The release workflow uses [vcpkg revision 9e593bb](https://github.com/microsoft/vcpkg/tree/9e593bb18ea69cc5095e012465dcd675a822ed0d), the upstream `windows-msvc` CMake preset, and the `x64-windows-static` triplet. The instructions and scripts are in the upstream source archive, including `.github/workflows/build-artifacts.yml` and `CMakePresets.json`.
