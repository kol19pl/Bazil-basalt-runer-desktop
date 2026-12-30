using BasaltRunner.Models;
using BasaltRunner.Services;
using BasaltRunner.ViewModels;
using Xunit;

namespace BasaltRunner.Tests;

public class ModelCapabilitiesTests
{
    [Theory]
    [InlineData("jesdga/Qwen4-35B-A3B-Basalt", true, 1_048_576)]
    [InlineData("jesdga/Qwen3-Coder-30B-Basalt", false, 262_144)]
    public void For_by_repo_id(string repoId, bool expectVision, int? expectMaxContext)
    {
        var caps = ModelCapabilities.For(new ModelEntry { Path = "x.basalt" }, repoId);
        Assert.NotNull(caps);
        Assert.Equal(expectVision, caps!.Vision);
        Assert.Equal(expectMaxContext, caps.MaxContext);
    }

    [Fact]
    public void For_unknown_repo_falls_back_to_file_name()
    {
        // nieznany RepoId + rozpoznawalna nazwa pliku → fallback po nazwie
        var caps = ModelCapabilities.For(new ModelEntry { Path = "qwen4-35b.basalt" }, "other/Unknown");
        Assert.NotNull(caps);
        Assert.True(caps!.Vision);
    }

    [Fact]
    public void For_unrecognized_returns_null()
    {
        Assert.Null(ModelCapabilities.For(new ModelEntry { Path = "x.basalt" }, "other/Unknown"));
    }

    [Theory]
    [InlineData("qwen4-35b.basalt", true)]
    [InlineData("deepseek-v4.basalt", true)]
    [InlineData("unknown-model.basalt", false)] // brak dopasowania → null
    public void For_by_file_name_fallback(string fileName, bool expectKnown)
    {
        var caps = ModelCapabilities.For(new ModelEntry { Path = fileName });
        if (expectKnown) Assert.NotNull(caps);
        else Assert.Null(caps);
    }
}

public class ModelSettingsTests
{
    [Fact]
    public void ClampToCapabilities_resets_unsupported_and_clamps_context()
    {
        var model = new ModelEntry
        {
            Path = "qwen3-coder.basalt", // bez vision i reasoning
            Vision = "on",
            VideoMaxTokens = 1024,
            ReasoningEffort = "high",
            ThinkingLoopTokens = 10,
            ReasoningWrapUp = "model",
            MaxContext = 1_000_000, // ponad 262144 dla tego modelu
        };
        model.Capabilities = ModelCapabilities.For(model);

        var changed = ModelSettings.ClampToCapabilities(model);

        Assert.True(changed);
        Assert.Null(model.Vision);
        Assert.Null(model.VideoMaxTokens);
        Assert.Null(model.ReasoningEffort);
        Assert.Null(model.ThinkingLoopTokens);
        Assert.Null(model.ReasoningWrapUp);
        Assert.Equal(262_144, model.MaxContext);
    }

    [Fact]
    public void ClampToCapabilities_no_capabilities_returns_false()
    {
        var model = new ModelEntry { Path = "totally-unknown.basalt", Vision = "on" };
        Assert.False(ModelSettings.ClampToCapabilities(model));
        Assert.Equal("on", model.Vision);
    }

    [Fact]
    public void Get_maps_model_properties()
    {
        var model = new ModelEntry
        {
            Path = "m.basalt",
            Alias = "mój model",
            MaxContext = 8192,
            Gpu = 1,
        };
        Assert.Equal("mój model", ModelSettings.Get(model, "alias"));
        Assert.Equal("8192", ModelSettings.Get(model, "max-context"));
        Assert.Equal("1", ModelSettings.Get(model, "gpu"));
        Assert.Equal("", ModelSettings.Get(model, "kv"));
        Assert.Equal("", ModelSettings.Get(model, "nieznany-klucz"));
    }
}