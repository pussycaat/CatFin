using System;
using System.Collections.Generic;
using Jellyfin.Plugin.CatFin.Configuration;
using Jellyfin.Plugin.CatFin.Messengers;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.CatFin;

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "CatFin";

    public override Guid Id => new("c0f1d1a4-6f0e-4d5b-9a53-3f1c7e2b8d64");

    public override string Description =>
        "Posts new films and episodes to Telegram, Discord and other messengers, episodes of a series as one message.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = GetType().Namespace + ".Configuration.config.html"
        };
    }
}

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<Api>(_ => new Api());
        serviceCollection.AddSingleton<IMessenger, Telegram>();
        serviceCollection.AddSingleton<IMessenger, Discord>();
        serviceCollection.AddSingleton<IMessenger, Slack>();
        serviceCollection.AddSingleton<IMessenger, MattermostAndRocketChat>();
        serviceCollection.AddSingleton<IMessenger, Matrix>();
        serviceCollection.AddSingleton<IMessenger, Signal>();
        serviceCollection.AddSingleton<IMessenger, Teams>();
        serviceCollection.AddSingleton<IMessenger, GoogleChat>();
        serviceCollection.AddSingleton<Announcer>();
        serviceCollection.AddSingleton<IStartupFilter, WebClient>();

        // The same instance for the timer and for the button in the settings.
        serviceCollection.AddSingleton<NewsService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<NewsService>());
    }
}
