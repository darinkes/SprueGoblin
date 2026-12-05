using SprueGoblin.Core.Platform;

namespace SprueGoblin.Tests.Platform;

public sealed class SecretStoreTests
{
    [Fact]
    public void SessionStore_PassesASecretToTheSystem_WhenItCanKeepIt()
    {
        var system = new MemoryStore(canKeep: true);
        var store = new SessionSecretStore(system);

        Assert.True(store.Save("ai-key:api.example.com", "sk-1"));

        Assert.Equal("sk-1", system.Saved["ai-key:api.example.com"]);
        Assert.Equal("sk-1", store.Read("ai-key:api.example.com"));
    }

    [Fact]
    public void SessionStore_KeepsASecretUntilTheAppCloses_WhenTheSystemCant()
    {
        var store = new SessionSecretStore(new MemoryStore(canKeep: false));

        Assert.False(store.Save("ai-key:api.example.com", "sk-1"));

        Assert.Equal("sk-1", store.Read("ai-key:api.example.com"));
        Assert.True(store.IsKeptForSessionOnly("ai-key:api.example.com"));
    }

    [Fact]
    public void SessionStore_Delete_RemovesItEverywhere()
    {
        var system = new MemoryStore(canKeep: true);
        var store = new SessionSecretStore(system);
        store.Save("ai-key:api.example.com", "sk-1");

        store.Delete("ai-key:api.example.com");

        Assert.Null(store.Read("ai-key:api.example.com"));
        Assert.Empty(system.Saved);
    }

    [Fact]
    public void WindowsCredentialManager_KeepsAndForgetsASecret()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Credential Manager is Windows only.");
            return;
        }

        var store = new WindowsCredentialStore();
        string name = "test-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.True(store.Save(name, "sk-ünïcode-1"));
            Assert.Equal("sk-ünïcode-1", store.Read(name));

            Assert.True(store.Save(name, "sk-2"));
            Assert.Equal("sk-2", store.Read(name));
        }
        finally
        {
            store.Delete(name);
        }

        Assert.Null(store.Read(name));
    }

    private sealed class MemoryStore(bool canKeep) : ISecretStore
    {
        public Dictionary<string, string> Saved { get; } = [];

        public string? Read(string name)
        {
            return Saved.TryGetValue(name, out string? secret) ? secret : null;
        }

        public bool Save(string name, string secret)
        {
            if (canKeep)
            {
                Saved[name] = secret;
            }

            return canKeep;
        }

        public void Delete(string name)
        {
            Saved.Remove(name);
        }
    }
}
