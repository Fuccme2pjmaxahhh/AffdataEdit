using System;
using System.Collections.Generic;
using Arcade.Gameplay;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose
{
    // "曲目信息" side card, opened by the right bar's songlist export button; its button starts the
    // preview selection and export. Like AdeScriptPanel, the card is cloned from the scene's problems
    // card and its rows from the chart tools form, so it shares their look and theming.
    public sealed class AdeSongInfo : MonoBehaviour
    {
        private AdeRightSideCard card;
        private RectTransform content;
        private TMP_Text status, difficultySection;
        private Transform textRowTemplate, actionRowTemplate, listRowTemplate;
        private TMP_Dropdown sideDropdown;
        // songlist side ids, as SideExtension.Id gives them.
        private static readonly string[] SideNames = { "0 · Light", "1 · Conflict", "2 · Colorless", "3 · Lephon", "4 · DarkLephon" };
        private TMP_Text sectionTemplate;
        private float textSize;
        private readonly List<(TMP_InputField input, Func<string> read)> fields = new List<(TMP_InputField, Func<string>)>();
        private ArcadeProjectMetadata shownMetadata;
        private int shownDifficulty = -1, themeRevision = -1;

        private void Start() => InitializeAsync().Forget();

        private async UniTaskVoid InitializeAsync()
        {
            // AdeScriptPanel waits a frame for the chart tools panel to bind its rows; do the same.
            await UniTask.NextFrame(destroyCancellationToken);
            if (!BuildCard()) { Debug.LogWarning("Song info card: the scene layout was not found."); return; }
            // The export button highlights while the card is open, like the other right bar entries.
            card.Entry = ArcadeComposeManager.Instance.RightBarView.Find("ExportSongList")?.GetComponent<Button>();
        }

        // Returns false until the card is built, so the caller can fall back to exporting directly.
        public bool Toggle()
        {
            if (!card) return false;
            if (!card.IsOpen && AdeProjectManager.Instance.CurrentProjectMetadata == null)
            {
                AdeToast.Instance.Show("请先打开本地谱面");
                return true;
            }
            card.Toggle();
            return true;
        }

        private void LateUpdate()
        {
            if (!card) return;
            if (themeRevision != AdeUiTheme.Revision)
            {
                themeRevision = AdeUiTheme.Revision;
                if (status) status.color = AdeUiTheme.Current.Muted;
            }
            var project = AdeProjectManager.Instance;
            bool available = project.CurrentProjectMetadata != null && !project.IsLoading;
            if (!card.IsOpen) return;
            if (!available) card.CloseImmediately();
            else if (shownMetadata != project.CurrentProjectMetadata || shownDifficulty != project.CurrentDifficulty) Refresh();
        }

        private bool BuildCard()
        {
            var compose = ArcadeComposeManager.Instance;
            var right = compose ? compose.RightBarView.parent : null;
            var problems = right ? right.Find("ProblemsCard") : null;
            var form = right ? right.Find("ChartTools/ChartToolsPanel/Pages/SC/Viewport/Content/参数") : null;
            textRowTemplate = form ? form.Find("自定义类型") : null;
            sectionTemplate = form ? form.Find("SC 参数")?.GetComponent<TMP_Text>() : null;
            actionRowTemplate = form ? form.Find("应用参数") : null;
            listRowTemplate = form ? form.Find("SC类型") : null;
            var action = actionRowTemplate ? actionRowTemplate.GetComponentInChildren<Button>(true) : null;
            if (!problems || !textRowTemplate || !sectionTemplate || !action || !listRowTemplate) return false;
            textSize = action.GetComponentInChildren<TMP_Text>(true).fontSize;

            var cardObject = Instantiate(problems.gameObject, right, false);
            cardObject.name = "SongInfoCard";
            card = cardObject.GetComponent<AdeRightSideCard>();
            var view = cardObject.transform.Find("View");
            var scroll = view ? view.Find("Problems")?.GetComponent<ScrollRect>() : null;
            content = view ? (RectTransform)view.Find("Problems/Viewport/Content") : null;
            status = view ? view.Find("Label")?.GetComponent<TMP_Text>() : null;
            var title = view ? view.Find("Header/Label")?.GetComponent<TMP_Text>() : null;
            if (!card || !scroll || !content || !status || !title) { Destroy(cardObject); card = null; return false; }
            view.gameObject.SetActive(false);
            scroll.horizontal = false;
            var contentFitter = content.GetComponent<ContentSizeFitter>();
            if (contentFitter) contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            foreach (Transform child in content) Destroy(child.gameObject);
            title.text = "曲目信息";
            status.textWrappingMode = TextWrappingModes.Normal;
            status.alignment = TextAlignmentOptions.TopLeft;
            if (status.TryGetComponent<LayoutElement>(out var statusSize)) statusSize.preferredHeight = -1;
            status.text = "导出 songlist 时使用。未改动的项为自动生成的默认值，清空即恢复默认；“刷新”让背景、反转背景和 side 重新跟随当前场景。";
            status.gameObject.SetActive(true);
            card.Opened += Refresh;

            // AA order and storage: illustrator, then chart designer, per difficulty; "\n" is a line break.
            difficultySection = Section("当前难度");
            DifficultyField("曲绘", d => d.JacketDesigner, (d, v) => d.JacketDesigner = v);
            DifficultyField("谱师", d => d.ChartDesigner, (d, v) => d.ChartDesigner = v);
            Section("songlist");
            // Empty fields show the value the export would generate; typing that value stores nothing.
            // Titles and folders without ASCII letters or digits give no ID; export then asks for one.
            SongField("歌曲 ID", "填写 song ID", m => AdeSongListExporter.DefaultId(m, AdeProjectManager.Instance.CurrentProjectFolder),
                m => m.SongId, (m, v) => m.SongId = v);
            SongField("曲包", m => AdeSongListExporter.DefaultSet, m => m.Set, (m, v) => m.Set = v);
            SongField("BPM 文本", AdeSongListExporter.DefaultBpmText, m => m.BpmText, (m, v) => m.BpmText = v);
            SongField("版本", _ => "", m => m.Version, (m, v) => m.Version = v);
            // songlist backgrounds never carry a skin key's "*"; the export strips it too.
            SideField();
            SongField("背景", m => SceneBackground(m), m => m.Background?.Trim().TrimStart('*'), (m, v) => m.Background = v);
            SongField("反转背景", m => AdeSongListExporter.InverseBackground(
                    string.IsNullOrWhiteSpace(m.Background) ? SceneBackground(m) : m.Background.Trim().TrimStart('*')) ?? "",
                m => m.BackgroundInverse?.Trim().TrimStart('*'), (m, v) => m.BackgroundInverse = v);
            // Two equal buttons with an 8-unit gap, like AdeScriptPanel's action pair (the template row is right-aligned and narrow).
            var actions = new GameObject("Actions", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            actions.layer = content.gameObject.layer;
            actions.transform.SetParent(content, false);
            var actionsLayout = actions.GetComponent<HorizontalLayoutGroup>();
            actionsLayout.spacing = 8;
            actionsLayout.childControlWidth = actionsLayout.childControlHeight = true;
            actionsLayout.childForceExpandWidth = actionsLayout.childForceExpandHeight = true;
            var actionsSize = actions.GetComponent<LayoutElement>();
            actionsSize.minHeight = actionsSize.preferredHeight = 44;
            actionsSize.flexibleHeight = 0;
            // Drops the saved bg, bg_inverse and side so they follow the current scene again, then re-reads all fields.
            AddAction(actions.transform, "刷新", () =>
            {
                var project = AdeProjectManager.Instance;
                var metadata = project.CurrentProjectMetadata;
                if (metadata == null) return;
                metadata.Background = metadata.BackgroundInverse = null;
                metadata.Side = null;
                metadata.WriteTo(project.ProjectMetadataFilePath);
                Refresh();
            });
            AddAction(actions.transform, "选择预览范围并导出", () =>
            {
                // The card covers the chart's right side; close it so both preview points can be picked.
                card.Close();
                GetComponent<AdeSongListExport>().Begin();
            });
            AdeUiTheme.Refresh();
            return true;
        }

        private TMP_Text Section(string text)
        {
            var section = Instantiate(sectionTemplate, content, false);
            section.name = text;
            section.gameObject.SetActive(true);
            section.text = text;
            return section;
        }

        private void DifficultyField(string label, Func<AdeChartDifficultyMetadata, string> get,
            Action<AdeChartDifficultyMetadata, string> set)
        {
            var project = AdeProjectManager.Instance;
            Field(label, "", () =>
            {
                var difficulty = project.CurrentProjectMetadata?.Difficulties[Difficulty()];
                return (difficulty == null ? "" : get(difficulty) ?? "").Replace("\n", "\\n");
            }, value =>
            {
                var metadata = project.CurrentProjectMetadata;
                var difficulty = metadata.Difficulties[Difficulty()];
                if (difficulty == null)
                {
                    if (value == null) return false;
                    difficulty = metadata.Difficulties[Difficulty()] = new AdeChartDifficultyMetadata();
                }
                set(difficulty, value?.Replace("\\n", "\n"));
                return true;
            });
        }

        private static string SceneBackground(ArcadeProjectMetadata metadata)
        {
            var (side, background) = AdeSongListExport.Scene();
            return AdeSongListExporter.DefaultBackground(background, metadata?.Side ?? side);
        }

        private static int SceneSide() => AdeSongListExport.Scene().side;

        // A chart tools dropdown row; shows the scene side unless one is saved, and picking the scene side saves nothing.
        private void SideField()
        {
            var row = Instantiate(listRowTemplate.gameObject, content, false).transform;
            row.name = "side";
            row.gameObject.SetActive(true);
            var text = row.GetComponentInChildren<TMP_Text>(true);
            AdeEditorText.Configure(text, textSize);
            text.text = "side";
            if (text.TryGetComponent<LayoutElement>(out var labelSize))
            {
                labelSize.minWidth = labelSize.preferredWidth = text.GetPreferredValues("反转背景").x + 4;
                labelSize.flexibleWidth = 0;
            }
            sideDropdown = row.GetComponentInChildren<TMP_Dropdown>(true);
            sideDropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            sideDropdown.ClearOptions();
            sideDropdown.AddOptions(new List<string>(SideNames));
            sideDropdown.captionText.fontSize = textSize;
            var dropdownSize = sideDropdown.GetComponent<LayoutElement>() ?? sideDropdown.gameObject.AddComponent<LayoutElement>();
            dropdownSize.minWidth = dropdownSize.preferredWidth = 0;
            dropdownSize.flexibleWidth = 1;
            if (row.TryGetComponent<HorizontalLayoutGroup>(out var layout))
            {
                layout.childControlWidth = true;
                layout.childForceExpandWidth = false;
            }
            sideDropdown.onValueChanged.AddListener(index =>
            {
                var project = AdeProjectManager.Instance;
                var metadata = project.CurrentProjectMetadata;
                if (metadata == null || metadata != shownMetadata) return;
                metadata.Side = index == SceneSide() ? (int?)null : index;
                metadata.WriteTo(project.ProjectMetadataFilePath);
                // The default bg depends on the side when the scene has no background of its own.
                Refresh();
            });
        }

        private void SongField(string label, Func<ArcadeProjectMetadata, string> fallback,
            Func<ArcadeProjectMetadata, string> get, Action<ArcadeProjectMetadata, string> set) =>
            SongField(label, "", fallback, get, set);

        private void SongField(string label, string hint, Func<ArcadeProjectMetadata, string> fallback,
            Func<ArcadeProjectMetadata, string> get, Action<ArcadeProjectMetadata, string> set)
        {
            var project = AdeProjectManager.Instance;
            Field(label, hint, () =>
            {
                var metadata = project.CurrentProjectMetadata;
                string value = get(metadata);
                return string.IsNullOrWhiteSpace(value) ? fallback(metadata) : value;
            }, value =>
            {
                var metadata = project.CurrentProjectMetadata;
                set(metadata, value == fallback(metadata) ? null : value);
                return true;
            });
        }

        private void AddAction(Transform parent, string text, UnityEngine.Events.UnityAction action)
        {
            var button = Instantiate(actionRowTemplate.GetComponentInChildren<Button>(true), parent, false);
            button.gameObject.SetActive(true);
            var size = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 0;
            size.flexibleWidth = 1;
            SetButton(button, text, action);
        }

        private void SetButton(Button button, string text, UnityEngine.Events.UnityAction action)
        {
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(action);
            button.name = text;
            var colors = button.colors; colors.fadeDuration = 0; button.colors = colors;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (!label) return;
            // Same as AdeScriptPanel.SetButton: the label fills the button, centred.
            AdeEditorText.Configure(label, textSize);
            label.text = text;
            label.alignment = TextAlignmentOptions.Center;
            foreach (var layout in button.GetComponents<LayoutGroup>()) layout.enabled = false;
            if (label.TryGetComponent<LayoutElement>(out var size)) size.ignoreLayout = true;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
        }

        // A chart tools text row: fixed label, then an input that takes the remaining width.
        private void Field(string label, string hint, Func<string> read, Func<string, bool> write)
        {
            var row = Instantiate(textRowTemplate.gameObject, content, false).transform;
            row.name = label;
            row.gameObject.SetActive(true);
            var text = row.GetComponentInChildren<TMP_Text>(true);
            AdeEditorText.Configure(text, textSize);
            text.text = label;
            if (text.TryGetComponent<LayoutElement>(out var labelSize))
            {
                labelSize.minWidth = labelSize.preferredWidth = text.GetPreferredValues("反转背景").x + 4;
                labelSize.flexibleWidth = 0;
            }
            var input = row.GetComponentInChildren<TMP_InputField>(true);
            input.onValueChanged = new TMP_InputField.OnChangeEvent();
            input.onEndEdit = new TMP_InputField.SubmitEvent();
            input.contentType = TMP_InputField.ContentType.Standard;
            input.characterLimit = 0;
            input.textComponent.fontSize = textSize;
            if (input.placeholder is TMP_Text placeholder)
            {
                // The template's placeholder is italic, larger and offset; match it to the input text.
                placeholder.text = hint;
                placeholder.fontStyle = FontStyles.Normal;
                placeholder.fontSize = textSize;
                placeholder.alignment = input.textComponent.alignment;
                var from = input.textComponent.rectTransform;
                var to = placeholder.rectTransform;
                to.anchorMin = from.anchorMin; to.anchorMax = from.anchorMax; to.pivot = from.pivot;
                to.offsetMin = from.offsetMin; to.offsetMax = from.offsetMax;
            }
            var inputSize = input.GetComponent<LayoutElement>() ?? input.gameObject.AddComponent<LayoutElement>();
            inputSize.minWidth = inputSize.preferredWidth = 0;
            inputSize.flexibleWidth = 1;
            if (row.TryGetComponent<HorizontalLayoutGroup>(out var layout))
            {
                layout.childControlWidth = true;
                layout.childForceExpandWidth = false;
            }
            input.onEndEdit.AddListener(value =>
            {
                var project = AdeProjectManager.Instance;
                if (project.CurrentProjectMetadata == null || project.CurrentProjectMetadata != shownMetadata) return;
                if (write(string.IsNullOrWhiteSpace(value) ? null : value.Trim()))
                    project.CurrentProjectMetadata.WriteTo(project.ProjectMetadataFilePath);
                // Defaults depend on other fields (bg_inverse on bg), and a cleared field shows its default again.
                Refresh();
            });
            fields.Add((input, read));
        }

        private int Difficulty() => Mathf.Clamp(AdeProjectManager.Instance.CurrentDifficulty, 0, AdeProjectManager.DIFFICULTY_COUNT - 1);

        private void Refresh()
        {
            var project = AdeProjectManager.Instance;
            shownMetadata = project.CurrentProjectMetadata;
            shownDifficulty = project.CurrentDifficulty;
            if (shownMetadata == null) return;
            difficultySection.text = "当前难度 · " + AdeProjectManager.DifficultyNames[Difficulty()];
            foreach (var (input, read) in fields) input.SetTextWithoutNotify(read());
            sideDropdown.SetValueWithoutNotify(Mathf.Clamp(shownMetadata.Side ?? SceneSide(), 0, SideNames.Length - 1));
            sideDropdown.RefreshShownValue();
        }
    }
}
