# Hardware preview encoding

The preview panel stores the encoder by vendor. For a manual selection AE tries that encoder in process, then through the FFmpeg pipe. Automatic selection tries native encoders first. A failed encode starts again at frame zero with a fresh audio mix. CPU x264 remains available.

Windows x64 loads `AffPreviewNvenc.dll` and three privately named FFmpeg libraries. Intel uses the oneVPL dispatcher, AMD uses AMF, and NVIDIA uses NVENC. Apple Silicon loads `libAffPreviewVideoToolbox.dylib`, which embeds the minimal FFmpeg VideoToolbox encoder and MP4 muxer. Both bridges use the same C entry points. The driver must open a hardware session at the selected resolution. The separate FFmpeg executable handles audio mixing and the final MP4 mux.

The input is limited-range BT.709 NV12 at 60 Hz. NVENC borrows the Unity buffer for synchronous upload. QSV, AMF and VideoToolbox use reference-counted encoder-owned frames that remain valid after submission. External and native paths use the same per-encoder quality settings.

## Rebuild

The canonical bridge source is `preview_encoder.c`. The player includes it in `encoder-bridge.tar.gz` alongside the corresponding library sources in `Assets/StreamingAssets/PreviewTools/Sources`. Run the relevant rebuild script from an empty working directory. The Windows script uses x64 w64devkit 2.12.0. The macOS script targets Apple Silicon and requires Xcode Command Line Tools, pkg-config and GNU make.

Copy the Windows bridge and three versioned DLLs to `Assets/Plugins/PreviewEncoder`, the CLI to `Assets/Editor/PreviewTools`, and the Apple Silicon dylib to `Assets/Plugins/PreviewEncoder/macOS`. Preserve the Unity plug-in import settings.
