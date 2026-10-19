using System.IO;
using System.Linq;
using AuroraRgb.Profiles.Generic_Application;
using Application = AuroraRgb.Profiles.Application;

namespace AuroraRgb.Utils;

/// <summary>
/// The name a profile shows in the sidebar: the name you gave it, otherwise the program name for
/// profiles you added yourself (they are all internally called "Generic Application"), otherwise the
/// built-in name.
/// </summary>
public static class ProfileDisplayNames
{
    public static string Get(Application application)
    {
        var id = application.Config.ID;
        if (Global.Configuration.ProfileDisplayNames.TryGetValue(id, out var custom) && !string.IsNullOrWhiteSpace(custom))
            return custom;

        if (application is GenericApplication)
        {
            var process = application.Config.ProcessNames.FirstOrDefault() ?? id;
            return Path.GetFileNameWithoutExtension(process);
        }

        return application.Config.Name;
    }
}
