using CloudSecNavi.Core;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App;

/// <summary>
/// 画面全体で共有する状態。起動時に読むのは設定ファイルと定義 (JSON) だけで、
/// ネットワークと SQL Server には利用者がボタンを押すまで触らない (低スペック PC でもすぐ起動するように)。
/// </summary>
public sealed class AppState
{
    public AppSettings Settings { get; private set; }
    public string SettingsPath { get; }
    public Definition Definition { get; private set; }
    public DefinitionManager Definitions { get; private set; }
    public FactStatusBook Facts { get; private set; }
    public FileHistoryStore FileStore { get; private set; }

    /// <summary>選択中の方式 (タブ間で共有)。</summary>
    public string? PatternId { get; private set; }

    /// <summary>選択中の端末 (null = 指定なし)。</summary>
    public string? DeviceId { get; private set; }

    public event Action? DefinitionChanged;
    public event Action? SelectionChanged;
    public event Action? FactsChanged;

    public AppState(string? settingsPath = null)
    {
        SettingsPath = settingsPath ?? AppSettings.DefaultPath;
        Settings = AppSettings.Load(SettingsPath);
        Definitions = new DefinitionManager(Settings.EffectiveDataRoot);
        Definition = Definitions.LoadCurrent();
        Facts = FactStatusBook.Load(Settings.EffectiveDataRoot);
        FileStore = new FileHistoryStore(Settings.EffectiveDataRoot);
        PatternId = Definition.Patterns.FirstOrDefault()?.Id;
    }

    public string DataRoot => Settings.EffectiveDataRoot;

    public Pattern? Pattern => PatternId is null ? null : Definition.Pattern(PatternId);

    /// <summary>SQL Server の保存先 (呼ぶたびに作るが、接続は使うときだけ)。</summary>
    public SqlHistoryStore SqlStore => new(Settings.ConnectionString);

    public IHistoryStore Store(StoreKind k) => k == StoreKind.File ? FileStore : SqlStore;

    public void Select(string? patternId, string? deviceId)
    {
        var changed = patternId != PatternId || deviceId != DeviceId;
        PatternId = patternId;
        DeviceId = deviceId;
        if (changed) SelectionChanged?.Invoke();
    }

    public void SelectPattern(string? patternId) => Select(patternId, DeviceId);

    public void SelectDevice(string? deviceId) => Select(PatternId, deviceId);

    public void ReplaceDefinition(Definition d)
    {
        Definition = d;
        if (PatternId is null || d.Pattern(PatternId) is null) PatternId = d.Patterns.FirstOrDefault()?.Id;
        DefinitionChanged?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void SaveFacts()
    {
        Facts.Save(DataRoot);
        FactsChanged?.Invoke();
    }

    public void SaveSettings() => Settings.Save(SettingsPath);

    /// <summary>データフォルダや接続文字列を変えたあと、保存先と定義を読み直す。</summary>
    public void ReloadAfterSettings()
    {
        Definitions = new DefinitionManager(DataRoot);
        Facts = FactStatusBook.Load(DataRoot);
        FileStore = new FileHistoryStore(DataRoot);
        ReplaceDefinition(Definitions.LoadCurrent());
        FactsChanged?.Invoke();
    }

    public IReadOnlySet<string> CheckedOf(string patternId) =>
        Settings.Checked.TryGetValue(patternId, out var l) ? l.ToHashSet(StringComparer.Ordinal) : new HashSet<string>();

    public void SetCheckedOne(string patternId, string key, bool on)
    {
        var set = CheckedOf(patternId).ToHashSet(StringComparer.Ordinal);
        if (on ? set.Add(key) : set.Remove(key)) SetChecked(patternId, set.OrderBy(x => x, StringComparer.Ordinal));
    }

    public void SetChecked(string patternId, IEnumerable<string> keys)
    {
        Settings.Checked[patternId] = keys.Distinct(StringComparer.Ordinal).ToList();
        SaveSettings();
    }
}
