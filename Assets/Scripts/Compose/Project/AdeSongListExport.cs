using System;
using System.IO;
using System.Threading;
using Arcade.Compose.Dialog;
using Arcade.Gameplay;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Arcade.Compose
{
    public sealed class AdeSongListExport : MonoBehaviour
    {
        private CancellationTokenSource selection;
        private AdeDualDialog overwriteDialog;
        private TMPro.TMP_Text overwriteHint;
        private string pendingFolder;
        private JObject pendingSong;

        private void Start()
        {
            // Opens the song info card, whose button starts the preview selection.
            AdeUiKit.CreateIconButton(ArcadeComposeManager.Instance.RightBarView, "ExportSongList", "ExportSongList", () =>
            {
                var info = GetComponent<AdeSongInfo>();
                if (!info || !info.Toggle()) Begin();
            });
            AdeUiTheme.Refresh();
        }

        public void Begin()
        {
            var project = AdeProjectManager.Instance;
            if (!ArcGameplayManager.Instance.IsLoaded || project.CurrentProjectMetadata == null || project.IsLoading)
            {
                AdeToast.Instance.Show("请先打开本地谱面");
                return;
            }
            if (!ArcadeComposeManager.Instance.IsEditorMode)
            {
                AdeToast.Instance.Show("请先切回编辑模式，再选择预览范围");
                return;
            }
            AdeOperationManager.Instance.TryExecuteOperation(() =>
            {
                selection?.Dispose();
                selection = new CancellationTokenSource();
                return new AdeOngoingOperation
                {
                    cancellation = selection, task = SelectPreview(selection.Token), keepSelection = true
                };
            });
        }

        private async UniTask SelectPreview(CancellationToken token)
        {
            var project = AdeProjectManager.Instance;
            string folder = project.CurrentProjectFolder;
            try
            {
                var (start, end) = await SelectRange("导出 songlist", token);
                if (folder != project.CurrentProjectFolder) return;
                var (side, background) = Scene();
                JObject song = AdeSongListExporter.Build(project.CurrentProjectMetadata, folder, start, end,
                    ArcGameplayManager.Instance.ChartAudioOffset, side, background);
                if ((long)song["songs"][0]["audioPreviewEnd"] > ArcGameplayManager.Instance.Length)
                    throw new ArgumentException("预览终点超过音频长度，请重新选择。");
                if (File.Exists(Path.Combine(folder, "songlist.json"))) ConfirmOverwrite(folder, song);
                else Write(folder, song, false);
            }
            catch (OperationCanceledException) { AdeToast.Instance.Show("已取消导出 songlist"); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is ArgumentException || error is JsonException)
            { AdeBasicSingleDialogContent.Instance.Show(error.Message, "导出失败"); }
        }

        internal static async UniTask<(int first, int second)> SelectRange(string purpose, CancellationToken token)
        {
            AdeToast.Instance.Show(purpose + "：点击片段起点，再点击终点；Esc 取消");
            var progress = Cysharp.Threading.Tasks.Progress.Create<int>(_ => { });
            int first = await AdeCursorManager.Instance.SelectTiming(progress, token, timingForArc: true);
            AdeToast.Instance.Show("请选择片段终点；Esc 取消");
            int second = await AdeCursorManager.Instance.SelectTiming(progress, token, timingForArc: true);
            token.ThrowIfCancellationRequested();
            return (first, second);
        }

        // The scene side and background that songlist side/bg default to.
        internal static (int side, string background) Scene()
        {
            var skin = JsonConvert.DeserializeObject<SkinPreference>(AdeSettings.GetString("AdeSkinDialog", "{}")) ?? new SkinPreference();
            return (skin.SkinSide.Id(), BackgroundFileName(skin));
        }

        // songlist bg is the background image's file name; skin keys can differ from it ("*name" specs,
        // quoted built-ins). Built-ins have no file and return null, so bg falls back to base_light/base_conflict.
        private static string BackgroundFileName(SkinPreference skin)
        {
            string key = skin.SelectedBackground;
            var host = AdeSkinHost.Instance;
            if (key == null || !host) return null;
            string path = null;
            if (skin.IsExternalBackground)
            {
                if (host.ExternalBackgrounds != null && host.ExternalBackgrounds.TryGetValue(key, out var external)) path = external.label;
            }
            else if (host.skinData != null && host.skinData.BackgroundDatas.TryGetValue(key, out var data)) path = data.background.label;
            if (string.IsNullOrEmpty(path) || path.StartsWith("<")) return null;
            return Path.GetFileNameWithoutExtension(path);
        }

        private void ConfirmOverwrite(string folder, JObject song)
        {
            if (!overwriteDialog)
            {
                overwriteDialog = AdeUiKit.CloneDialog(AdeDialogManager.Instance.FormTemplate, "ExportSongListDialog");
                overwriteDialog.Title.text = "导出 songlist";
                overwriteDialog.LeftButtonText.text = "覆盖导出";
                overwriteDialog.RightButtonText.text = "取消";
                overwriteHint = AdeUiKit.CreateLabelRow(AdeUiKit.Content(overwriteDialog),
                    AdeBasicSingleDialogContent.Instance.Content.transform, "");
                AdeUiKit.SetOnClick(overwriteDialog.RightButton, () => overwriteDialog.Close());
                AdeUiKit.SetOnClick(overwriteDialog.LeftButton, () =>
                {
                    overwriteDialog.Close();
                    Write(pendingFolder, pendingSong, true);
                });
            }
            pendingFolder = folder;
            pendingSong = song;
            overwriteHint.text = "该文件已存在：\n" + Path.Combine(folder, "songlist.json")
                + "\n\n将替换整个文件；原文件保留为 songlist.json.bak。";
            overwriteHint.color = AdeUiTheme.Current.Text;
            overwriteDialog.Open();
        }

        private static void Write(string folder, JObject song, bool overwrite)
        {
            try
            {
                AdeSongListExporter.Write(folder, song, overwrite);
                AdeToast.Instance.Show("已导出 " + Path.Combine(folder, "songlist.json"));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            { AdeBasicSingleDialogContent.Instance.Show(error.Message, "导出失败"); }
        }

        private void OnDestroy()
        {
            selection?.Cancel();
            selection?.Dispose();
        }
    }
}
