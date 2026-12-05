using System;
using System.IO;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Arcade.Compose.Feature
{
    // Keep GPU requests and pipe writes in flight while the next chart frame renders.
    internal sealed class PreviewFrameQueue : IDisposable
    {
        private sealed class Slot
        {
            internal NativeArray<byte> Data;
            internal AsyncGPUReadbackRequest Request;
            internal bool Pending, Ready, Failed;
            internal Task Written = Task.CompletedTask;
            internal readonly Action<AsyncGPUReadbackRequest> Complete;

            internal Slot(int size)
            {
                Data = new NativeArray<byte>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                Complete = request => { Failed = request.hasError; Ready = true; };
            }

            internal void WaitForGpu()
            {
                // Unity expires request handles shortly after completion. Latch the result in the callback.
                if (Pending && !Ready) Request.WaitForCompletion();
                Pending = false;
            }
        }

        private const int ReadAhead = 3;
        private readonly Slot[] slots = new Slot[6];
        private readonly Stream stream;
        private readonly PreviewHardwareEncoder native;
        private readonly byte[] transfer;
        private readonly Material material;
        private readonly RenderTexture packed;
        private int submitted, retired;
        private Task lastWrite = Task.CompletedTask;

        internal static Shader FindShader()
        {
            if (!SystemInfo.supportsAsyncGPUReadback || SystemInfo.graphicsShaderLevel < 35) return null;
            var shader = Resources.Load<Shader>("AffdataEdit/PreviewNV12");
            return shader && shader.isSupported ? shader : null;
        }

        internal PreviewFrameQueue(Shader shader, int width, int height, Stream stream, PreviewHardwareEncoder native)
        {
            this.stream = stream;
            this.native = native;
            int size = checked(width * height * 3 / 2);
            if (native == null) transfer = new byte[size];
            material = new Material(shader);
            material.SetInt("_SourceHeight", height);
            packed = new RenderTexture(width / 4, height * 3 / 2, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear) { name = "MP4 NV12", filterMode = FilterMode.Point };
            try
            {
                if (!packed.Create()) throw new IOException("无法创建视频颜色转换画布。");
                for (int i = 0; i < slots.Length; i++) slots[i] = new Slot(size);
            }
            catch { Dispose(); throw; }
        }

        internal void Submit(RenderTexture frame)
        {
            var slot = slots[submitted % slots.Length];
            slot.Written.GetAwaiter().GetResult();
            var previous = RenderTexture.active;
            try { Graphics.Blit(frame, packed, material); }
            finally { RenderTexture.active = previous; }
            slot.Ready = false;
            slot.Failed = false;
            slot.Request = AsyncGPUReadback.RequestIntoNativeArray(ref slot.Data, packed, 0, TextureFormat.RGBA32, slot.Complete);
            slot.Pending = true;
            submitted++;
            if (submitted - retired > ReadAhead) Retire();
        }

        private void Retire()
        {
            var slot = slots[retired++ % slots.Length];
            slot.WaitForGpu();
            if (slot.Failed || (!slot.Ready && slot.Request.hasError)) throw new IOException("显卡视频帧读取失败。");
            var preceding = lastWrite;
            lastWrite = slot.Written = Task.Run(async () => {
                await preceding.ConfigureAwait(false);
                if (native != null)
                {
                    native.Write(slot.Data);
                    return;
                }
                slot.Data.CopyTo(transfer);
                stream.Write(transfer, 0, transfer.Length);
            });
        }

        internal void Finish()
        {
            while (retired < submitted) Retire();
            lastWrite.GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            try { lastWrite.GetAwaiter().GetResult(); }
            finally
            {
                foreach (var slot in slots)
                {
                    if (slot == null) continue;
                    slot.WaitForGpu();
                    if (slot.Data.IsCreated) slot.Data.Dispose();
                }
                if (packed) { packed.Release(); Object.Destroy(packed); }
                if (material) Object.Destroy(material);
            }
        }
    }
}
