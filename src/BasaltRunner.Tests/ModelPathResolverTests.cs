using BasaltRunner.Services;
using Xunit;

namespace BasaltRunner.Tests;

public class ModelPathResolverTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "basalt-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _modelsDir;
    private readonly string _engineDir;

    public ModelPathResolverTests()
    {
        _modelsDir = Path.Combine(_root, "models");
        _engineDir = Path.Combine(_root, "engine");
        Directory.CreateDirectory(_modelsDir);
        Directory.CreateDirectory(_engineDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* best effort */ }
    }

    [Fact]
    public void Resolve_full_existing_path_returns_it()
    {
        var file = Path.Combine(_modelsDir, "model.basalt");
        File.WriteAllText(file, "x");
        var resolved = ModelPathResolver.Resolve(file, _modelsDir, _engineDir);
        Assert.Equal(file, resolved);
    }

    [Fact]
    public void Resolve_relative_name_found_in_models_dir()
    {
        var file = Path.Combine(_modelsDir, "model.basalt");
        File.WriteAllText(file, "x");
        var resolved = ModelPathResolver.Resolve("model.basalt", _modelsDir, _engineDir);
        Assert.Equal(file, resolved);
    }

    [Fact]
    public void Resolve_relative_name_found_in_engine_dir()
    {
        var file = Path.Combine(_engineDir, "sub", "model.basalt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        var resolved = ModelPathResolver.Resolve(Path.Combine("sub", "model.basalt"), _modelsDir, _engineDir);
        Assert.Equal(file, resolved);
    }

    [Fact]
    public void Resolve_missing_file_returns_null()
    {
        Assert.Null(ModelPathResolver.Resolve("missing.basalt", _modelsDir, _engineDir));
    }

    [Fact]
    public void Resolve_empty_path_returns_null()
    {
        Assert.Null(ModelPathResolver.Resolve("", _modelsDir, _engineDir));
        Assert.Null(ModelPathResolver.Resolve(null, _modelsDir, _engineDir));
    }

    [Fact]
    public void Resolve_prefers_models_dir_over_engine_dir()
    {
        var inModels = Path.Combine(_modelsDir, "model.basalt");
        var inEngine = Path.Combine(_engineDir, "model.basalt");
        File.WriteAllText(inModels, "x");
        Directory.CreateDirectory(_engineDir);
        File.WriteAllText(inEngine, "x");
        var resolved = ModelPathResolver.Resolve("model.basalt", _modelsDir, _engineDir);
        Assert.Equal(inModels, resolved);
    }
}