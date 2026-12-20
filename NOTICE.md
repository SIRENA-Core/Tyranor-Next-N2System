# Tyranor Next · N2System

Engine: [CommitteeOfZero/nitrosharp](https://github.com/CommitteeOfZero/nitrosharp/tree/e3869842bb5bdd5ed95344027297620cd54454a6),
rebuild e3869842bb5bdd5ed95344027297620cd54454a6 (MIT).
See [LICENSE.TXT](engine/nitrosharp/LICENSE.TXT) and [THIRDPARTY.md](engine/nitrosharp/THIRDPARTY.md).

Android integration takes architectural inspiration from AetherKiri/AetherN2System
(NativeAOT shared library, C ABI, borrowed RGBA frames). The Java/JNI launcher,
Gradle project and build tooling continue from this repository. The managed host
is implemented against NitroSharp directly.

## Android dependencies

- Google Gson 2.11.0 (Apache License 2.0; see assets/licenses/Apache-2.0.txt).

- Veldrid d07d54f013203b1d9eb5b0af951e30c20c5d970a (Eric Mellino and contributors,
  MIT; see third_party/veldrid/LICENSE). Android builds compile the included source
  with optional core/KHR command lookup; the upstream desktop build uses its local NuGet.
- StbImageSharp 2.30.16 (StbImageSharpTeam, Unlicense OR MIT).
- FreeType, VL Gothic and associated notices are included under assets/licenses.
