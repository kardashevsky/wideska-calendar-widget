using System.IO;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    private static async Task TestGoogleSignInClientSelectionAsync(string directory)
    {
        using (var resource = typeof(GoogleOAuthConfiguration).Assembly.GetManifestResourceStream("Wideska.GoogleOAuth.Client.json"))
            Check(resource is null || GoogleOAuthConfiguration.Bundled is not null,
                "A build containing a shared OAuth configuration must have a valid Desktop OAuth client");
        var emptyProvider = new FakeProvider { Connected = false };
        using (var empty = new MainViewModel(new LocalStore(Path.Combine(directory, "missing-google-client")), emptyProvider))
        {
            await empty.InitializeAsync();
            if (GoogleOAuthConfiguration.Bundled is null)
            {
                await empty.ConnectAsync();
                Check(!empty.HasCredentials && !empty.Connected && emptyProvider.LastClientId == "" && empty.Status.Length > 0,
                    "Unconfigured source builds must explain the missing shared connection without launching authorization");
            }
            else
            {
                await empty.ConnectAsync();
                Check(empty.Connected && !empty.HasCustomCredentials && emptyProvider.LastClientId == GoogleOAuthConfiguration.Bundled.ClientId,
                    "A bundled client must enable the normal constructor's connection without custom settings");
            }
            await empty.ShutdownAsync();
        }
        var publicClient = new GoogleOAuthConfiguration("wideska-public-test.apps.googleusercontent.com", "synthetic-public-secret");
        var provider = new FakeProvider { Connected = false };
        var store = new LocalStore(Path.Combine(directory, "shared-google-client"));
        using (var model = new MainViewModel(store, provider, publicClient))
        {
            await model.InitializeAsync();
            Check(model.HasCredentials && !model.HasCustomCredentials && !model.CanUseWideskaConnection,
                "A shared-client build must be ready for one-button connection without importing a file");
            await model.ConnectAsync();
            Check(model.Connected && provider.LastClientId == publicClient.ClientId && provider.LastClientSecret == publicClient.ClientSecret,
                "The default connection must pass the application client to the existing OAuth provider");
            Check(model.Settings.ClientId == "" && model.Settings.ClientSecret == "",
                "Using the shared client must not copy its configuration into the user's custom settings");
            async Task Disconnect()
            {
                model.DisconnectCommand.Execute(null);
                for (int i = 0; i < 200 && !model.DisconnectCommand.CanExecute(null); i++) await Task.Delay(10);
                Check(!model.Connected && model.DisconnectCommand.CanExecute(null), "Changing connection mode must allow a clean disconnect first");
            }
            await Disconnect();
            string path = Path.Combine(directory, "custom-google-client.json");
            await File.WriteAllTextAsync(path, """{"installed":{"client_id":"custom-test.apps.googleusercontent.com","client_secret":"synthetic-custom-secret"}}""");
            await model.ImportCredentialsAsync(path);
            Check(model.HasCustomCredentials && model.CanUseWideskaConnection, "Advanced import must select a custom client and offer returning to Wideska");
            await model.ConnectAsync();
            Check(provider.LastClientId == "custom-test.apps.googleusercontent.com" && provider.LastClientSecret == "synthetic-custom-secret",
                "An imported custom client must take precedence over the shared client");
            await Disconnect();
            model.UseWideskaConnectionCommand.Execute(null);
            Check(!model.HasCustomCredentials && model.HasCredentials && !model.CanUseWideskaConnection,
                "Returning to Wideska must clear only the custom configuration and retain default sign-in readiness");
            await model.ConnectAsync();
            Check(provider.LastClientId == publicClient.ClientId, "Returning to Wideska must restore the shared client without another file import");
            await model.ShutdownAsync();
        }
        var legacyStore = new LocalStore(Path.Combine(directory, "legacy-google-client"));
        await legacyStore.WriteAsync("settings.bin", new WidgetSettings { ClientId = "legacy-test.apps.googleusercontent.com", ClientSecret = "synthetic-legacy-secret" }, true);
        var legacyProvider = new FakeProvider { Connected = false };
        using var legacy = new MainViewModel(legacyStore, legacyProvider, publicClient);
        await legacy.InitializeAsync();
        await legacy.ConnectAsync();
        Check(legacyProvider.LastClientId == "legacy-test.apps.googleusercontent.com" && legacy.HasCustomCredentials,
            "Existing encrypted custom settings must retain their original OAuth client after updating");
        await legacy.ShutdownAsync();
    }
}
