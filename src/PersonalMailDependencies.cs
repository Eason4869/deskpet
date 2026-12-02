using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Dafeiyu
{
    internal static class PersonalMailDependencies
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        static bool enabled;

        internal static void Ensure()
        {
            // The mail libraries and renderer use the same pinned memory assemblies.
            MarkdownDependencies.Ensure();
            lock (gate)
            {
                if (enabled) return;
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                enabled = true;
            }
        }

        static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            var requested = new AssemblyName(args.Name);
            lock (gate)
            {
                Assembly found;
                if (!loaded.TryGetValue(requested.Name, out found))
                {
                    using (var stream = typeof(PersonalMailDependencies).Assembly.GetManifestResourceStream("Dafeiyu.PersonalMail." + requested.Name + ".dll"))
                    {
                        if (stream == null) return null;
                        using (var buffer = new MemoryStream())
                        {
                            stream.CopyTo(buffer);
                            found = Assembly.Load(buffer.ToArray());
                        }
                    }
                    loaded.Add(requested.Name, found);
                }
                // The archive reader still uses older versions of two support libraries.
                return String.Equals(found.FullName, requested.FullName, StringComparison.OrdinalIgnoreCase) ? found : null;
            }
        }
    }
}
