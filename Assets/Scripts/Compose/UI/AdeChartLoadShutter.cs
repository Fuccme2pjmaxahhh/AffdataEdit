using System;
using System.IO;
using System.Threading;
using Arcade.Audio;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Arcade.Compose
{
    internal sealed class AdeChartLoadShutter : IDisposable
    {
        private const float ProgressPerSecond = .85f;
        private const string ResourcesPath = "AffdataEdit/ChartLoad/";
        private static readonly int Progress = Shader.PropertyToID("_Progress");
        private static readonly int BlurAxis = Shader.PropertyToID("_BlurAxis");
        private Material mask, blur;
        private BassClip closeCue, openCue;
        private RawImage overlay;
        private RenderTexture background;

        public async UniTask CloseAsync(CancellationToken token)
        {
            var shutter = AdeShutterManager.Instance;
            if (!shutter || !shutter.isActiveAndEnabled ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            await UniTask.WaitForEndOfFrame(token);
            if (!mask) mask = new Material(Resources.Load<Shader>(ResourcesPath + "AdpTriangleShutter"));
            if (!blur) blur = new Material(Resources.Load<Shader>(ResourcesPath + "AdpShutterBlur"));
            CaptureBackground();
            if (!background) return;

            overlay = new GameObject("ChartLoadShutter", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            var rect = overlay.rectTransform;
            rect.SetParent(shutter.Left.parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            overlay.texture = background;
            overlay.material = mask;
            if (!closeCue) closeCue = LoadCue("ChartLoadClose.wav");
            await AnimateAsync(true, closeCue, token);
        }

        public async UniTask OpenAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!overlay) return;
            if (!openCue) openCue = LoadCue("ChartLoadOpen.wav");
            await AnimateAsync(false, openCue, token);
        }

        private static BassClip LoadCue(string file) =>
            BassClip.Load(Path.Combine(Application.streamingAssetsPath, "Audio", file));

        private void CaptureBackground()
        {
            var snapshot = ScreenCapture.CaptureScreenshotAsTexture();
            if (!snapshot) return;
            int width = Mathf.Max(1, snapshot.width / 4), height = Mathf.Max(1, snapshot.height / 4);
            var previous = RenderTexture.active;
            var work = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                background = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
                background.filterMode = work.filterMode = FilterMode.Bilinear;
                background.wrapMode = work.wrapMode = TextureWrapMode.Clamp;
                Graphics.Blit(snapshot, background);
                for (int pass = 0; pass < 2; pass++)
                {
                    blur.SetVector(BlurAxis, new Vector4(1, 0, 0, 0));
                    Graphics.Blit(background, work, blur);
                    blur.SetVector(BlurAxis, new Vector4(0, 1, 0, 0));
                    Graphics.Blit(work, background, blur);
                }
                mask.SetFloat("_Aspect", snapshot.width / (float)snapshot.height);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(work);
                Object.Destroy(snapshot);
            }
        }

        private async UniTask AnimateAsync(bool close, BassClip cue, CancellationToken token)
        {
            mask.SetFloat("_OutTransition", close ? 0 : 1);
            BassAudio.PlayOneShot(cue, BassAudio.Bus.Music);
            double start = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                float progress = Mathf.Clamp01((float)(Time.realtimeSinceStartupAsDouble - start) * ProgressPerSecond);
                mask.SetFloat(Progress, progress);
                if (progress >= 1) return;
                await UniTask.NextFrame(token);
            }
        }

        public void Hide()
        {
            if (overlay)
            {
                overlay.gameObject.SetActive(false);
                Object.Destroy(overlay.gameObject);
                overlay = null;
            }
            if (background) RenderTexture.ReleaseTemporary(background);
            background = null;
        }

        public void Dispose()
        {
            Hide();
            Object.Destroy(mask);
            Object.Destroy(blur);
            Object.Destroy(closeCue);
            Object.Destroy(openCue);
        }
    }
}
