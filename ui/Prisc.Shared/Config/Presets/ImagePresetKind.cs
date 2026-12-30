using System;
using System.Collections.Generic;
using System.Linq;

namespace Prisc.Config.Presets
{
    /// <summary>
    /// The image editor's save presets as an <see cref="IPresetKind{T}"/>: the four built-ins of
    /// <see cref="ImageSavePreset.BuiltIns"/> and the user's own in
    /// <see cref="SettingsEditor.CustomImageSavePresets"/>. A key is the preset's Guid in "N"
    /// format (<see cref="KeyOf"/> / <see cref="IdOfKey"/>).
    /// </summary>
    public sealed class ImagePresetKind : IPresetKind<ImageSavePreset>, IPresetDisplayOrdering, IPresetMenuPresentation
    {
        private readonly SettingsEditor _editor;

        public ImagePresetKind(SettingsEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        /// <summary>A preset id as a key.</summary>
        public static string KeyOf(Guid id) => id.ToString("N");

        /// <summary>The preset id a key names, or <see cref="Guid.Empty"/> for one that is no Guid
        /// (<see cref="CustomPresets.MoreKey"/> among them).</summary>
        public static Guid IdOfKey(string key) => Guid.TryParse(key, out var id) ? id : Guid.Empty;

        public IReadOnlyList<ImageSavePreset> BuiltIns => ImageSavePreset.BuiltIns;

        public IReadOnlyList<ImageSavePreset> Custom => (_editor.CustomImageSavePresets ?? new List<ImageSavePreset>()).Where(p => p != null).ToList();

        public void SetCustom(List<ImageSavePreset> presets) => _editor.CustomImageSavePresets = presets;

        public List<string> DisplayOrder
        {
            get => _editor.ImageSavePresetOrder;
            set => _editor.ImageSavePresetOrder = value;
        }

        public bool IsHidden(string id) =>
            _editor.HiddenImageSavePresets?.Contains(id, StringComparer.OrdinalIgnoreCase) == true;

        public void SetHidden(string id, bool hidden)
        {
            if (IsHidden(id) == hidden || (hidden && CustomPresets.Find(this, id) == null))
                return;
            var list = (_editor.HiddenImageSavePresets ?? new()).Where(k =>
                !String.Equals(k, id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hidden) list.Add(id);
            _editor.HiddenImageSavePresets = list.Count == 0 ? null : list;
        }

        public string Label(string id) =>
            _editor.ImageSavePresetLabels?.TryGetValue(id, out var label) == true ? label : null;

        public void SetBuiltInLabel(string id, string label)
        {
            var preset = CustomPresets.Find(this, id);
            if (preset == null || !preset.IsBuiltIn) return;
            var labels = new Dictionary<string, string>(_editor.ImageSavePresetLabels ?? new());
            var trimmed = label?.Trim();
            if (String.IsNullOrEmpty(trimmed) || trimmed == Prisc.Localization.Loc.Translate(NameOf(preset)))
                labels.Remove(id);
            else labels[id] = trimmed;
            _editor.ImageSavePresetLabels = labels.Count == 0 ? null : labels;
        }

        public bool IsCustomized => _editor.HiddenImageSavePresets?.Count > 0 || _editor.ImageSavePresetLabels?.Count > 0;
        public void Reset() { _editor.HiddenImageSavePresets = null; _editor.ImageSavePresetLabels = null; }

        public string IdOf(ImageSavePreset preset) => KeyOf(preset.Id);

        public string NameOf(ImageSavePreset preset) => preset.Name ?? "";

        public string NewId() => KeyOf(Guid.NewGuid());

        /// <summary>A custom preset has no description (only a built-in says what it is for), so
        /// a duplicated built-in does not carry one the user can neither see nor keep current.</summary>
        public ImageSavePreset WithIdentity(ImageSavePreset preset, string id, string name) =>
            preset with { Id = IdOfKey(id), Name = name ?? "", Description = "" };

        public ImageSavePreset CreateNew() => new() { Name = Prisc.Localization.Loc.T("SettingsExtra_034bb9060503"), Format = ImageSaveFormat.WebP, Quality = 85, ShowInFolder = true };

        public string Summarize(ImageSavePreset preset) => ImageSavePreset.Summarize(preset);

        public bool ValuesEqual(ImageSavePreset a, ImageSavePreset b)
        {
            if (a == null || b == null)
                return ReferenceEquals(a, b);

            return Values(a) == Values(b);

            // a field the format ignores is not a difference: a PNG preset's leftover quality (the
            // dialog keeps it while the format is switched) writes the same file as any other
            static ImageSavePreset Values(ImageSavePreset p) => p with
            {
                Id = Guid.Empty,
                Name = "",
                Description = "",
                Quality = p.IsLossy ? p.Quality : 0,
                Lossless = p.Format == ImageSaveFormat.WebP && p.Lossless,
                JpegBackground = p.Format == ImageSaveFormat.Jpeg ? p.JpegBackground : default,
            };
        }

        /// <summary><see cref="SettingsEditor.LastSavePresetId"/> as a key: <see cref="Guid.Empty"/>
        /// is <see cref="CustomPresets.MoreKey"/>. Setting null puts it back to Maximum quality.</summary>
        public string LastUsedKey
        {
            get => _editor.LastSavePresetId == Guid.Empty ? CustomPresets.MoreKey : KeyOf(_editor.LastSavePresetId);
            set => _editor.LastSavePresetId = value == null
                ? ImageSavePreset.MaximumQualityId
                : value == CustomPresets.MoreKey ? Guid.Empty : IdOfKey(value);
        }

        /// <summary>The Copy default and the last-used preset fall back to Maximum quality when they
        /// named the removed preset.</summary>
        public void OnRemoved(string id)
        {
            SetHidden(id, false);
            var removed = IdOfKey(id);
            if (removed == Guid.Empty)
                return;

            if (_editor.DefaultCopyPresetId == removed)
                _editor.DefaultCopyPresetId = ImageSavePreset.MaximumQualityId;
            if (_editor.LastSavePresetId == removed)
                _editor.LastSavePresetId = ImageSavePreset.MaximumQualityId;
        }
    }
}
