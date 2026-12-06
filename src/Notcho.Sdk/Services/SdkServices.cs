namespace Notcho;

/// <summary>The SDK's own services, for the host to register once: chips use them, and never register them.</summary>
public static class SdkServices
{
    /// <summary>Everything marked [Singleton] in the SDK: Secrets, RemoteImages, SystemControlsService.</summary>
    public static IServiceCollection AddNotchoSdk(this IServiceCollection services) => services.AddNotchoSdkServices();
}
