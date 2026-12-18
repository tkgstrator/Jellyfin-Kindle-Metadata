using System.Net.Http;
using Jellyfin.Plugin.Kindle.Catalog;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.Local;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Kindle;

/// <summary>
/// Registers plugin services for constructor injection into metadata and image providers.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<EpubMetadataReader>();
        serviceCollection.AddSingleton<IBookCatalog>(provider => new BookCatalog(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(NamedClient.Default),
            CurrentConfiguration,
            provider.GetRequiredService<ILogger<BookCatalog>>()));
    }

    private static PluginConfiguration CurrentConfiguration()
        => Plugin.Instance?.Configuration ?? new PluginConfiguration();
}
