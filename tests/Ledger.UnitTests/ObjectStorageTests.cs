using System.Text;
using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ledger.UnitTests;

public sealed class ObjectStorageTests : IDisposable
{
    private readonly string _parent = Directory.CreateTempSubdirectory("ledger-storage-").FullName;
    private readonly FileSystemObjectStorage _storage;

    public ObjectStorageTests() => _storage = new FileSystemObjectStorage(Path.Combine(_parent, "root"));

    public void Dispose() => Directory.Delete(_parent, recursive: true);

    [Fact]
    public async Task Stores_and_reads_an_object()
    {
        await PutAsync("files/a.txt", "hello");

        Assert.Equal("hello", await ReadAsync("files/a.txt"));
    }

    [Fact]
    public async Task Writing_the_same_key_replaces_the_object()
    {
        await PutAsync("files/a.txt", "a long first version");
        await PutAsync("files/a.txt", "second");

        Assert.Equal("second", await ReadAsync("files/a.txt"));
        Assert.Single(Directory.GetFiles(_parent, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Deleting_removes_the_object_and_can_be_repeated()
    {
        await PutAsync("files/a.txt", "hello");

        await _storage.DeleteAsync("files/a.txt", default);
        await _storage.DeleteAsync("files/a.txt", default);

        Assert.Null(await _storage.OpenReadAsync("files/a.txt", default));
    }

    [Fact]
    public async Task A_missing_key_reads_as_null()
        => Assert.Null(await _storage.OpenReadAsync("nowhere/missing.txt", default));

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("files/../../outside.txt")]
    [InlineData("../root-sibling/outside.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("files/..")]
    public async Task Keys_outside_the_root_folder_are_rejected(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => PutAsync(key, "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.OpenReadAsync(key, default));
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.DeleteAsync(key, default));
    }

    [Theory]
    [InlineData("Endpoint")]
    [InlineData("Bucket")]
    [InlineData("AccessKey")]
    [InlineData("SecretKey")]
    public void S3_without_a_setting_is_refused(string missing)
    {
        var settings = S3Settings();
        settings.Remove($"ObjectStorage:{missing}");

        var error = Assert.Throws<OptionsValidationException>(() => Resolve(settings));

        Assert.Contains($"ObjectStorage:{missing}", error.Message);
    }

    [Fact]
    public void The_provider_setting_chooses_the_implementation()
    {
        Assert.IsType<S3ObjectStorage>(Resolve(S3Settings()));
        Assert.IsType<FileSystemObjectStorage>(Resolve([]));
    }

    private static Dictionary<string, string?> S3Settings() => new()
    {
        ["ObjectStorage:Provider"] = "S3",
        ["ObjectStorage:Endpoint"] = "https://storage.test",
        ["ObjectStorage:Bucket"] = "reports",
        ["ObjectStorage:AccessKey"] = "test-access",
        ["ObjectStorage:SecretKey"] = "test-secret"
    };

    private static IObjectStorage Resolve(Dictionary<string, string?> settings)
        => new ServiceCollection()
            .AddObjectStorage(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider()
            .GetRequiredService<IObjectStorage>();

    private Task PutAsync(string key, string text)
        => _storage.PutAsync(key, new MemoryStream(Encoding.UTF8.GetBytes(text)), "text/plain", default);

    private async Task<string> ReadAsync(string key)
    {
        await using var stream = await _storage.OpenReadAsync(key, default);
        return await new StreamReader(stream!).ReadToEndAsync();
    }
}
