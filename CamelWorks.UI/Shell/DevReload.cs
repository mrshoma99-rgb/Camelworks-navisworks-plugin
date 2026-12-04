using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace CamelWorks.UI.Shell
{
    /// <summary>
    /// Runs ribbon presses from the newest developer build, so a change is tried without
    /// restarting Navisworks.
    ///
    /// Navisworks loads an add-in once and never unloads it, and the files it loaded stay locked
    /// until it closes. So a developer build is not installed over this one: tools/dev-reload.ps1
    /// compiles it into a folder of its own, with every CamelWorks assembly renamed after the build
    /// (CamelWorks.UI.d0412153012 and so on), and points the dev folder's current.txt at it. A
    /// press then loads that build beside this one and runs the press there. The new names are
    /// what make that safe: nothing in the new build can bind to a type of the old one, and its
    /// compiled XAML finds its own resources.
    ///
    /// Only an install that carries DevReload.on beside this DLL forwards anything; the local
    /// build script adds it and the release build does not. Each build loaded stays in memory until
    /// Navisworks closes, which is the price of not restarting.
    /// </summary>
    internal static class DevReload
    {
        private static readonly Dictionary<string, string> Folders =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static bool _resolving;
        private static string? _stamp;
        private static MethodInfo? _execute;

        /// <summary>The folder developer builds are written to.</summary>
        internal static string DevFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "CamelWorks", "dev");

        /// <summary>
        /// Run a press in the newest developer build, when this install takes them.
        /// </summary>
        /// <param name="commandId">The ribbon command.</param>
        /// <param name="said">Something to tell the user: a problem with the build, or what the build said.</param>
        /// <returns>True when the developer build ran the press, so this build must not.</returns>
        internal static bool TryForward(string commandId, out string? said)
        {
            said = null;

            if (!Enabled()) return false;

            var pointer = Path.Combine(DevFolder, "current.txt");
            if (!File.Exists(pointer)) return false;

            try
            {
                var lines = File.ReadAllLines(pointer);
                if (lines.Length < 2) return false;

                var folder = lines[0].Trim();
                var stamp = lines[1].Trim();

                if (!string.Equals(stamp, _stamp, StringComparison.Ordinal) || _execute == null)
                {
                    var file = Path.Combine(folder, "CamelWorks.UI." + stamp + ".dll");

                    if (!File.Exists(file))
                    {
                        said = "The developer build " + stamp + " is missing " + file
                               + ". Running the installed build instead.";
                        return false;
                    }

                    Folders[stamp] = folder;
                    Resolve();

                    var assembly = Assembly.LoadFrom(file);
                    var entry = assembly.GetType("CamelWorks.UI.Shell.DevEntry", throwOnError: true)!;

                    _execute = entry.GetMethod("Execute", BindingFlags.Public | BindingFlags.Static);
                    _stamp = stamp;
                }

                said = _execute!.Invoke(null, new object[] { commandId }) as string;
                return true;
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;

                _execute = null;
                _stamp = null;

                said = "The developer build could not run this command, so the installed build ran it.\n\n"
                       + inner.GetType().Name + ": " + inner.Message;
                return false;
            }
        }

        private static bool Enabled()
        {
            var here = Path.GetDirectoryName(typeof(DevReload).Assembly.Location);
            return !string.IsNullOrEmpty(here) && File.Exists(Path.Combine(here!, "DevReload.on"));
        }

        /// <summary>
        /// Finds a developer build's own assemblies, which are named after the build and live in
        /// its folder, where the CLR would never look.
        /// </summary>
        private static void Resolve()
        {
            if (_resolving) return;
            _resolving = true;

            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                var name = new AssemblyName(args.Name).Name ?? string.Empty;

                foreach (var build in Folders)
                {
                    if (!name.EndsWith("." + build.Key, StringComparison.OrdinalIgnoreCase)) continue;

                    var file = Path.Combine(build.Value, name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }

                return null;
            };
        }
    }
}
