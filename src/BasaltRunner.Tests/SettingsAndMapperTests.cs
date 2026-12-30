using System.Text.Json;
using BasaltRunner.Models;
using BasaltRunner.Services;
using Xunit;

namespace BasaltRunner.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "basalt-settings-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    [Fact]
    public void Save_then_load_roundtrips()
    {
        Directory.CreateDirectory(_dir);
        var settings = new AppSettings
        {
            Port = 9090,
            EngineVersion = "1.2.3",
            ModelsDir = @"C:\models",
            Models = [new ModelEntry { Path = @"C:\models\a.basalt", Alias = "a" }],
        };

        SettingsStore.Save(_dir, settings);
        var loaded = SettingsStore.Load(_dir);

        Assert.Equal(9090, loaded.Port);
        Assert.Equal("1.2.3", loaded.EngineVersion);
        Assert.Equal(@"C:\models", loaded.ModelsDir);
        Assert.Single(loaded.Models);
        Assert.Equal(@"C:\models\a.basalt", loaded.Models[0].Path);
    }

    [Fact]
    public void Load_missing_file_returns_defaults()
    {
        var loaded = SettingsStore.Load(Path.Combine(_dir, "nie-exystuje"));
        Assert.Equal(8080, loaded.Port);
        Assert.Empty(loaded.Models);
    }

    [Fact]
    public void Load_corrupt_file_keeps_copy_and_returns_defaults()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ to jest zepsuty json ]]]");

        var loaded = SettingsStore.Load(_dir);

        Assert.Equal(8080, loaded.Port); // domyślne
        Assert.True(File.Exists(path + ".corrupt"), "kopia uszkodzonego pliku nie została zachowana");
    }

    [Fact]
    public void Save_is_atomic_no_tmp_leftover()
    {
        Directory.CreateDirectory(_dir);
        SettingsStore.Save(_dir, new AppSettings());
        Assert.False(File.Exists(Path.Combine(_dir, "settings.json.tmp")));
        Assert.True(File.Exists(Path.Combine(_dir, "settings.json")));
    }
}

public class ModelConfigServiceApplyTests
{
    [Fact]
    public void Apply_overrides_only_non_null_values()
    {
        var baseConfig = new EngineModelConfig
        {
            Path = "a.basalt",
            Alias = "a",
            MaxContext = 8192,
            Temperature = 0.7,
            Kv = "fp16",
        };
        var override_ = new EngineModelConfig
        {
            MaxContext = 32768,      // nadpisuje
            Kv = null,               // nie nadpisuje (null = brak wartości)
            Vision = "on",           // dodaje nową
        };

        ModelConfigService.Apply(baseConfig, override_);

        Assert.Equal(32768, baseConfig.MaxContext);
        Assert.Equal("fp16", baseConfig.Kv);
        Assert.Equal("on", baseConfig.Vision);
        Assert.Equal(0.7, baseConfig.Temperature);
    }

    [Fact]
    public void Apply_overrides_path_and_alias_when_set()
    {
        var baseConfig = new EngineModelConfig { Path = "old.basalt", Alias = "old" };
        var override_ = new EngineModelConfig { Path = "new.basalt", Alias = "new" };

        ModelConfigService.Apply(baseConfig, override_);

        Assert.Equal("new.basalt", baseConfig.Path);
        Assert.Equal("new", baseConfig.Alias);
    }
}

public class EngineModelMapperTests
{
    [Fact]
    public void Map_copies_settings_fields()
    {
        var model = new ModelEntry
        {
            Path = @"C:\models\model.basalt",
            Alias = "mój",
            MaxContext = 16384,
            Temperature = 0.6,
        };

        var cfg = EngineModelMapper.Map(model);

        Assert.Equal("C:/models/model.basalt", cfg.Path); // forward slashes
        Assert.Equal("mój", cfg.Alias);
        Assert.Equal(16384, cfg.MaxContext);
        Assert.Equal(0.6, cfg.Temperature);
    }

    [Fact]
    public void Map_defaults_alias_to_file_name()
    {
        var cfg = EngineModelMapper.Map(new ModelEntry { Path = @"C:\m\model.basalt" });
        Assert.Equal("model", cfg.Alias);
    }

    [Fact]
    public void RelativePath_makes_engine_relative()
    {
        var engine = @"C:\app\engine";
        var inside = EngineModelMapper.RelativePath(@"C:\app\engine\sub\model.basalt", engine);
        Assert.Equal("sub/model.basalt", inside);

        var outside = EngineModelMapper.RelativePath(@"D:\models\model.basalt", engine);
        Assert.Equal("D:/models/model.basalt", outside);

        var relative = EngineModelMapper.RelativePath("models/model.basalt", engine);
        Assert.Equal("models/model.basalt", relative);
    }

    [Fact]
    public void RelativePath_does_not_match_sibling_prefix()
    {
        // "...\engine2" nie może pasować do prefiksu "...\engine"
        var result = EngineModelMapper.RelativePath(@"C:\app\engine2\model.basalt", @"C:\app\engine");
        Assert.Equal("C:/app/engine2/model.basalt", result);
    }
}