using Microsoft.Extensions.Options;

namespace Ledger.BuildingBlocks.Infrastructure.Storage;

public enum ObjectStorageProvider
{
    /// <summary>A local folder: development and tests.</summary>
    FileSystem,
    /// <summary>Any service that speaks the S3 protocol (production: Hetzner Object Storage).</summary>
    S3
}

public sealed class ObjectStorageOptions
{
    public const string Section = "ObjectStorage";

    public ObjectStorageProvider Provider { get; set; } = ObjectStorageProvider.FileSystem;

    /// <summary>Folder of the <see cref="ObjectStorageProvider.FileSystem"/> provider. Empty: a folder in the temp directory.</summary>
    public string? RootPath { get; set; }

    /// <summary>S3 endpoint, e.g. "https://fsn1.your-objectstorage.com".</summary>
    public string? Endpoint { get; set; }

    public string? Bucket { get; set; }
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
}

/// <summary>Stops the application at startup when the S3 provider is not fully configured.</summary>
public sealed class ObjectStorageOptionsValidator : IValidateOptions<ObjectStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, ObjectStorageOptions options)
    {
        if (options.Provider != ObjectStorageProvider.S3)
            return ValidateOptionsResult.Success;

        var failures = new List<string>();

        Require(options.Endpoint, nameof(options.Endpoint));
        Require(options.Bucket, nameof(options.Bucket));
        Require(options.AccessKey, nameof(options.AccessKey));
        Require(options.SecretKey, nameof(options.SecretKey));

        if (!string.IsNullOrWhiteSpace(options.Endpoint)
            && !(Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) && uri.Scheme is ("https" or "http")))
        {
            failures.Add($"{ObjectStorageOptions.Section}:{nameof(options.Endpoint)} must be an absolute http(s) URL.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);

        void Require(string? value, string setting)
        {
            if (string.IsNullOrWhiteSpace(value))
                failures.Add($"{ObjectStorageOptions.Section}:{setting} is required with the S3 provider.");
        }
    }
}
