// Core-only tests: no game client or Dalamud native services are used.
namespace Dalamud.Configuration;
public interface IPluginConfiguration
{
    int Version { get; set; }
}
