using Ledger.BuildingBlocks.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ledger.BuildingBlocks.Infrastructure.Storage;

public static class ObjectStorageExtensions
{
    /// <summary>
    /// Registers <see cref="IObjectStorage"/> with the provider chosen in <c>ObjectStorage:Provider</c>.
    /// The settings are validated when the host starts.
    /// </summary>
    public static IServiceCollection AddObjectStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<ObjectStorageOptions>, ObjectStorageOptionsValidator>();
        services.AddOptions<ObjectStorageOptions>()
            .Bind(configuration.GetSection(ObjectStorageOptions.Section))
            .ValidateOnStart();

        services.AddSingleton<IObjectStorage>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ObjectStorageOptions>>().Value;

            return options.Provider == ObjectStorageProvider.S3
                ? new S3ObjectStorage(options)
                : new FileSystemObjectStorage(options.RootPath);
        });

        return services;
    }
}
