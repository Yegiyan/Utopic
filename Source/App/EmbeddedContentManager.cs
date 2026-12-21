using System;
using System.IO;
using Microsoft.Xna.Framework.Content;

namespace Utopic;

internal sealed class EmbeddedContentManager(IServiceProvider services) : ContentManager(services)
{
    protected override Stream OpenStream(string assetName)
    {
        string resource = $"Content/{assetName.Replace('\\', '/')}.xnb";
        return typeof(EmbeddedContentManager).Assembly.GetManifestResourceStream(resource)
            ?? throw new ContentLoadException($"Missing embedded asset '{resource}'.");
    }
}
