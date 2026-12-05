using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Arcade.Compose
{
    // Small metadata conversion and atomic output, independent of editor UI or chart rendering.
    public static class AdeSongListExporter
    {
        internal static (int start, int end) AudioRange(int first, int second, int audioOffset)
        {
            long start = Math.Min((long)first, second) + audioOffset;
            long end = Math.Max((long)first, second) + audioOffset;
            if (start < 0 || end <= start || end > int.MaxValue)
                throw new ArgumentException("预览范围须在音频时间 0 ms 之后，且终点晚于起点。");
            return ((int)start, (int)end);
        }

        public static JObject Build(ArcadeProjectMetadata project, string folder, int first, int second,
            int audioOffset, int side, string background)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            var (start, end) = AudioRange(first, second, audioOffset);
            string id = Identifier(project.SongId);
            if (id.Length == 0) id = DefaultId(project, folder);
            if (id.Length == 0) throw new ArgumentException("曲名和文件夹名无法生成歌曲 ID，请在“曲目信息”中填写歌曲 ID。");
            float bpm = ValidBpm(project.BaseBpm);
            if (project.Side.HasValue) side = project.Side.Value;
            background = string.IsNullOrWhiteSpace(project.Background) ? DefaultBackground(background, side)
                : project.Background.Trim().TrimStart('*');
            var difficulties = new JArray();
            for (int i = 0; i < AdeProjectManager.DIFFICULTY_COUNT; i++)
            {
                var metadata = project.Difficulties != null && i < project.Difficulties.Length ? project.Difficulties[i] : null;
                if (i >= 3 && metadata == null && !File.Exists(Path.Combine(folder, i + ".aff"))) continue;
                // Ratings are free text such as "Future 10+"; the level is the last word.
                string ratingText = (metadata?.Rating ?? "").Trim();
                int space = ratingText.LastIndexOf(' ');
                if (space >= 0) ratingText = ratingText.Substring(space + 1);
                bool plus = ratingText.EndsWith("+", StringComparison.Ordinal);
                if (!int.TryParse(plus ? ratingText.Substring(0, ratingText.Length - 1) : ratingText,
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out int rating) || rating < 0) rating = -1;
                var difficulty = new JObject
                {
                    ["ratingClass"] = i, ["rating"] = rating,
                    ["chartDesigner"] = metadata?.ChartDesigner?.Trim() ?? "",
                    ["jacketDesigner"] = metadata?.JacketDesigner?.Trim() ?? ""
                };
                if (plus && rating >= 0) difficulty["ratingPlus"] = true;
                if (rating >= 11) difficulty["legacy11"] = true;
                bool audioOverride = Exists(folder, i, ".ogg", ".mp3", ".wav", ".opus");
                if (audioOverride)
                {
                    difficulty["audioOverride"] = true;
                    float difficultyBpm = metadata != null && metadata.BaseBpm > 0 ? ValidBpm(metadata.BaseBpm) : bpm;
                    difficulty["bpm_base"] = difficultyBpm;
                    difficulty["bpm"] = difficultyBpm.ToString(CultureInfo.InvariantCulture);
                }
                if (Exists(folder, i, ".jpg") || File.Exists(Path.Combine(folder, "1080_" + i + ".jpg"))
                    || File.Exists(Path.Combine(folder, i + "_256.jpg")) || File.Exists(Path.Combine(folder, "1080_" + i + "_256.jpg")))
                    difficulty["jacketOverride"] = true;
                difficulties.Add(difficulty);
            }
            string bpmText = string.IsNullOrWhiteSpace(project.BpmText) ? DefaultBpmText(project) : project.BpmText.Trim();
            string set = string.IsNullOrWhiteSpace(project.Set) ? DefaultSet : project.Set.Trim();
            var song = new JObject
            {
                ["id"] = id, ["title_localized"] = new JObject { ["en"] = project.Title ?? "" },
                ["artist"] = project.Artist ?? "", ["bpm"] = bpmText,
                ["bpm_base"] = bpm, ["set"] = set, ["purchase"] = "",
                ["audioPreview"] = start, ["audioPreviewEnd"] = end, ["side"] = side,
                ["bg"] = background
            };
            // Like Arcaea's songlist, bg_inverse sits right after bg.
            string inverse = string.IsNullOrWhiteSpace(project.BackgroundInverse)
                ? InverseBackground(background) : project.BackgroundInverse.Trim().TrimStart('*');
            if (inverse != null) song["bg_inverse"] = inverse;
            song["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            song["version"] = project.Version?.Trim() ?? "";
            song["difficulties"] = difficulties;
            return new JObject { ["songs"] = new JArray(song) };
        }

        // Values used when the matching song info field is left empty; the song info card shows them prefilled.
        internal const string DefaultSet = "base";
        internal static string DefaultId(ArcadeProjectMetadata project, string folder)
        {
            string id = Identifier(project.Title);
            return id.Length > 0 ? id : Identifier(new DirectoryInfo(folder).Name);
        }
        internal static string DefaultBpmText(ArcadeProjectMetadata project) => ValidBpm(project.BaseBpm).ToString(CultureInfo.InvariantCulture);
        internal static string DefaultBackground(string sceneBackground, int side) =>
            (sceneBackground ?? (side == 1 || side == 4 ? "base_conflict" : "base_light")).TrimStart('*');

        private static float ValidBpm(float bpm) => float.IsNaN(bpm) || float.IsInfinity(bpm) || bpm <= 0 ? 100 : bpm;
        private static bool Exists(string folder, int difficulty, params string[] extensions)
        {
            foreach (string extension in extensions)
                if (File.Exists(Path.Combine(folder, difficulty + extension))) return true;
            return false;
        }
        private static string Identifier(string text)
        {
            var id = new StringBuilder();
            foreach (char character in (text ?? "").ToLowerInvariant())
                if (character >= 'a' && character <= 'z' || character >= '0' && character <= '9' || character == '_') id.Append(character);
            return id.ToString();
        }
        // Same as AA's SongListHelper.GetInverseBackground: rei/yugamu swap, otherwise the last
        // "_side"/"-side" run anywhere in the name is swapped (light/conflict, solarsphere/darksphere).
        private const string SideRegex = @"((_|-)(light|conflict|solarsphere|darksphere))+";
        private static readonly Dictionary<string, string> InverseSides = new Dictionary<string, string>
        {
            ["light"] = "conflict", ["conflict"] = "light", ["darksphere"] = "solarsphere", ["solarsphere"] = "darksphere"
        };

        internal static string InverseBackground(string name)
        {
            if (name == "rei") return "yugamu";
            if (name == "yugamu") return "rei";
            var matches = Regex.Matches(name, SideRegex);
            if (matches.Count < 1) return null;
            var match = matches[matches.Count - 1];
            string value = match.Value;
            // Like AA, a repeated run ("_light_conflict") is not a single side and has no inverse.
            if (!InverseSides.TryGetValue(value.Substring(1), out string replacement)) return null;
            return name.Substring(0, match.Index) + value[0] + replacement + name.Substring(match.Index + value.Length);
        }

        public static void Write(string folder, JObject songList, bool overwrite)
        {
            string output = Path.Combine(folder, "songlist.json");
            string json = songList.ToString(Formatting.Indented);
            string temporary = Path.Combine(folder, ".songlist-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, json, new UTF8Encoding(false));
                if (overwrite && File.Exists(output)) File.Replace(temporary, output, output + ".bak");
                else File.Move(temporary, output);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
