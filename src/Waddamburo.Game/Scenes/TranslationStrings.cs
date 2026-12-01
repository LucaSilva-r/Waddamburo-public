using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Waddamburo.Game.Scenes;

/// <summary>
/// The text of a translation project's texture replacements, one file per language: strings/&lt;lang&gt;.json maps a
/// replacement's key (<c>WxH/hash.override</c>) to its text boxes' ids and their text. The .override files keep only
/// the layout (boxes, shapes, style names), shared by every language. A box missing in a language takes the
/// <see cref="Fallback"/> language's text; a replacement with no text in either is not applied (the original shows).
/// Replacements written before languages (text inline, boxes without ids) still draw their inline text.
/// </summary>
public sealed class TranslationStrings(string projectRoot)
{
    public const string Folder = "strings";

    // ponytail: one fixed fallback language; a per-project setting when a project is not English-first.
    public const string DefaultFallback = "en";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Dictionary<string, JsonObject> _files = new(StringComparer.Ordinal);

    public string Root { get; } = projectRoot;
    public string Language { get; set; } = DefaultFallback;
    public string Fallback { get; } = DefaultFallback;

    private string file(string language) => Path.Combine(Root, Folder, language + ".json");

    /// <summary>The languages with a strings file, the fallback and the current one.</summary>
    public IReadOnlyList<string> Languages
    {
        get
        {
            var dir = Path.Combine(Root, Folder);
            var found = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>() : [];
            return found.Append(Fallback).Append(Language).Concat(_files.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        }
    }

    private JsonObject strings(string language)
    {
        if (_files.TryGetValue(language, out var loaded)) return loaded;
        var path = file(language);
        JsonObject result = [];
        if (File.Exists(path))
            try { result = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? []; }
            catch (JsonException error) { Console.Error.WriteLine($"Translation strings ignored ({path}): {error.Message}"); }
        return _files[language] = result;
    }

    /// <summary>Forgets what was read: the files are read again (after a merge or another program's edit).</summary>
    public void Reload() => _files.Clear();

    public string? Get(string language, string key, string id) =>
        strings(language)[key] is JsonObject boxes && boxes[id] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Sets (null or empty: removes) one box's text in a language, written at once.</summary>
    public void Set(string language, string key, string id, string? text)
    {
        var all = strings(language);
        if (string.IsNullOrEmpty(text))
        {
            if (all[key] is not JsonObject boxes || !boxes.Remove(id)) return;
            if (boxes.Count == 0) all.Remove(key);
        }
        else
        {
            if (all[key] is not JsonObject boxes) all[key] = boxes = [];
            boxes[id] = text;
        }
        save(language);
    }

    private void save(string language)
    {
        var sorted = new JsonObject();
        foreach (var (key, boxes) in strings(language).OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            sorted[key] = boxes?.DeepClone();
        Directory.CreateDirectory(Path.Combine(Root, Folder));
        File.WriteAllText(file(language), sorted.ToJsonString(Indented) + "\n");
        _files[language] = sorted;
    }

    /// <summary>
    /// Fills a composition's text boxes with their text in <paramref name="language"/> (else the fallback's, else the
    /// inline text of an old replacement). False: it has text boxes and none of them has any text (show the original).
    /// </summary>
    public bool Fill(TextureTextComposition composition, string key, string? language = null)
    {
        language ??= Language;
        bool anyBox = false, anyText = false;
        foreach (var box in composition.Boxes)
        {
            if (box.IsShape) continue;
            anyBox = true;
            if (box.Id.Length > 0)
                box.Text = Get(language, key, box.Id) ?? Get(Fallback, key, box.Id) ?? box.Text;
            anyText |= box.Text.Length > 0;
        }
        return !anyBox || anyText;
    }

    /// <summary>
    /// Moves a composition's text into the strings of <paramref name="language"/> (ids given to boxes without one) and
    /// clears it from the boxes, so the composition holds the layout alone. Text equal to the fallback's in another
    /// language is not stored (it stays untranslated). Boxes no longer in the composition lose their text everywhere.
    /// </summary>
    public void Store(TextureTextComposition composition, string key, string? language = null)
    {
        language ??= Language;
        var taken = composition.Boxes.Select(static b => b.Id).Where(static id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        int next = 1;
        foreach (var box in composition.Boxes)
        {
            if (box.IsShape) continue;
            if (box.Id.Length == 0 || !used.Add(box.Id)) // new, or a copy of another box: a name of its own
            {
                while (!taken.Add($"t{next}")) next++;
                box.Id = $"t{next}";
                used.Add(box.Id);
            }
            var text = language != Fallback && box.Text == Get(Fallback, key, box.Id) ? null : box.Text;
            Set(language, key, box.Id, text);
            box.Text = "";
        }
        foreach (var other in Languages)
            if (strings(other)[key] is JsonObject boxes)
                foreach (var id in boxes.Select(static pair => pair.Key).Where(id => !used.Contains(id)).ToArray())
                    Set(other, key, id, null);
    }

    /// <summary>Removes a replacement's text in every language (the replacement was deleted).</summary>
    public void Forget(string key)
    {
        foreach (var language in Languages)
            if (strings(language).Remove(key)) save(language);
    }

    /// <summary>The size a key names (<c>WxH/...</c>), what its composition is read against.</summary>
    public static (int Width, int Height) SizeOf(string key) =>
        key.Split('/')[0].Split('x') is [var w, var h] && int.TryParse(w, out var width) && int.TryParse(h, out var height) ? (width, height) : (1, 1);

    /// <summary>
    /// An override's bytes with its text in the language filled in, for rendering. Artwork (not a composition) comes
    /// back as it is; null: no text in this language or the fallback (the original texture stays).
    /// </summary>
    public byte[]? Localize(string key, byte[] bytes, string? language = null)
    {
        if (bytes is not [(byte)'{', ..]) return bytes;
        var (width, height) = SizeOf(key);
        var composition = TextureTextComposition.Read(JsonNode.Parse(bytes), width, height);
        if (composition.Boxes.All(static b => b.IsShape || b.Id.Length == 0)) return bytes;
        return Fill(composition, key, language) ? composition.Encode() : null;
    }

    /// <summary>
    /// Moves the inline text of every replacement made before languages into the fallback language's strings. Returns
    /// how many replacements were rewritten.
    /// </summary>
    public int Migrate()
    {
        var overrides = Path.Combine(Root, "texture-overrides");
        if (!Directory.Exists(overrides)) return 0;
        int moved = 0;
        foreach (var path in Directory.EnumerateFiles(overrides, "*.override", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes is not [(byte)'{', ..]) continue;
            var key = Path.GetRelativePath(overrides, path).Replace('\\', '/');
            var (width, height) = SizeOf(key);
            TextureTextComposition composition;
            try { composition = TextureTextComposition.Read(JsonNode.Parse(bytes), width, height); }
            catch (Exception error) when (error is InvalidDataException or JsonException) { continue; }
            if (!composition.Boxes.Any(static b => !b.IsShape && (b.Id.Length == 0 || b.Text.Length > 0))) continue;
            Store(composition, key, Fallback);
            File.WriteAllBytes(path, composition.Encode());
            moved++;
        }
        return moved;
    }
}
