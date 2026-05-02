using Rocket.API;
using Rocket.Core.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using System.Linq;
using System.Text;
using Rocket.Core.Extensions;
using AsmResolver.IO;
using AsmResolver.PE;
using AsmResolver.PE.DotNet.Builder;
using AsmResolver.PE.DotNet.Metadata.Strings;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AsmResolver.PE.DotNet.Metadata.Tables.Rows;

namespace Rocket.Core.Plugins
{
    public sealed class RocketPluginManager
    {
        public delegate void PluginsLoaded();
        public event PluginsLoaded OnPluginsLoaded;

        private static List<Assembly> pluginAssemblies;
        private static List<GameObject> plugins = new List<GameObject>();
        internal static List<IRocketPlugin> Plugins { get { return plugins.Select(g => g.GetComponent<IRocketPlugin>()).Where(p => p != null).ToList<IRocketPlugin>(); } }

        private Dictionary<AssemblyName, string> libraries = new Dictionary<AssemblyName, string>();

        private static int assemblyIdCounter = 0;
        private static HashSet<string> blacklistEntries;
        private static readonly string BlacklistFileName = "blacklist.rm_reloader";

        public List<IRocketPlugin> GetPlugins()
        {
            return Plugins;
        }

        public IRocketPlugin GetPlugin(Assembly assembly)
        {
            return plugins.Select(g => g.GetComponent<IRocketPlugin>()).Where(p => p != null && p.GetType().Assembly == assembly).FirstOrDefault();
        }

        public IRocketPlugin GetPlugin(string name)
        {
            return plugins.Select(g => g.GetComponent<IRocketPlugin>()).Where(p => p != null && ((IRocketPlugin)p).Name == name).FirstOrDefault();
        }

        private Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                AssemblyName requestedName = new AssemblyName(args.Name);
                var matchesByName = libraries.Where(lib => string.Equals(lib.Key.Name, requestedName.Name));

                var bestMatch = matchesByName.FirstOrDefault(lib => lib.Key.Version == requestedName.Version);
                if (string.IsNullOrEmpty(bestMatch.Value))
                {
                    bestMatch = matchesByName.OrderByDescending(lib => lib.Key.Version).FirstOrDefault();
                }
                if (!string.IsNullOrEmpty(bestMatch.Value))
                {
                    if (requestedName.Version != null)
                    {
                        if (bestMatch.Key.Version == null)
                        {
                            Logging.Logger.LogWarning($"Rocket best match for dependency {requestedName} has no configured version: {bestMatch.Key} at {bestMatch.Value}");
                        }
                        else if (bestMatch.Key.Version < requestedName.Version)
                        {
                            Logging.Logger.LogWarning($"Rocket best match for dependency {requestedName} version is older than requested: {bestMatch.Key} at {bestMatch.Value}");
                        }
                    }

                    return Assembly.Load(File.ReadAllBytes(bestMatch.Value));
                }
            }
            catch (Exception ex)
            {
                Logging.Logger.LogException(ex, "Rocket caught exception resolving dependency: " + args.Name);
            }

            Logging.Logger.LogError("Rocket could not find dependency: " + args.Name);
            return null;
        }

        public void Initialize()
        {
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            SDG.Framework.Modules.ModuleHook.PreVanillaAssemblyResolvePostRedirects += OnAssemblyResolve;
            loadPlugins();
        }

        public Type GetMainTypeFromAssembly(Assembly assembly)
        {
            return RocketHelper.GetTypesFromInterface(assembly, "IRocketPlugin").FirstOrDefault();
        }

        private void loadPlugins()
        {
            blacklistEntries = null;
            LoadBlacklist();

            libraries = FindAssembliesInDirectory(Environment.LibrariesDirectory);
            foreach(KeyValuePair<AssemblyName,string> pair in FindAssembliesInDirectory(Environment.PluginsDirectory))
            {
                if(!libraries.ContainsKey(pair.Key))
                    libraries.Add(pair.Key,pair.Value);
            }

            foreach (KeyValuePair<AssemblyName, string> pair in libraries)
            {
                Logging.Logger.Log($"Rocket dependency registered: {pair.Key} at {pair.Value}");
            }

            pluginAssemblies = LoadAssembliesFromDirectory(Environment.PluginsDirectory);
            List<Type> pluginImplemenations = RocketHelper.GetTypesFromInterface(pluginAssemblies, "IRocketPlugin");
            foreach (Type pluginType in pluginImplemenations)
            {
                GameObject plugin = new GameObject(pluginType.Name, pluginType);
                Object.DontDestroyOnLoad(plugin);
                plugins.Add(plugin);
            }
            OnPluginsLoaded.TryInvoke();
        }

        private void unloadPlugins() {
            for(int i = plugins.Count; i > 0; i--)
            {
                Object.Destroy(plugins[i-1]);
            }
            plugins.Clear();
        }

        public void Reload()
        {
            unloadPlugins();
            loadPlugins();
        }

        public void ReloadSinglePlugin(string pluginName)
        {
            int index = plugins.FindIndex(g =>
            {
                var p = g.GetComponent<IRocketPlugin>();
                return p != null && string.Equals(p.Name, pluginName, StringComparison.OrdinalIgnoreCase);
            });

            if (index < 0)
            {
                Logging.Logger.LogError("Plugin not found: " + pluginName);
                return;
            }

            var oldGo = plugins[index];
            var oldPlugin = oldGo.GetComponent<IRocketPlugin>();
            var oldAssembly = oldPlugin.GetType().Assembly;

            Object.Destroy(oldGo);
            plugins.RemoveAt(index);

            string dllPath = null;
            foreach (FileInfo file in new DirectoryInfo(Environment.PluginsDirectory).GetFiles("*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    byte[] raw = File.ReadAllBytes(file.FullName);
                    var testImage = PEImage.FromBytes(raw);
                    var meta = testImage.DotNetDirectory?.Metadata;
                    if (meta == null) continue;
                    var strings = meta.GetStream<StringsStream>();
                    var tables = meta.GetStream<TablesStream>();
                    ref var row = ref tables.GetTable<AssemblyDefinitionRow>(TableIndex.Assembly).GetRowRef(1);
                    string name = strings.GetStringByIndex(row.Name);
                    if (string.Equals(name, pluginName, StringComparison.OrdinalIgnoreCase))
                    {
                        dllPath = file.FullName;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Logging.Logger.LogError(ex, "Could not inspect assembly: " + file.Name);
                }
            }

            if (dllPath == null)
            {
                Logging.Logger.LogError("Could not find DLL for plugin: " + pluginName);
                return;
            }

            try
            {
                byte[] rawAssembly = File.ReadAllBytes(dllPath);
                Assembly assembly = Assembly.Load(ModifyAssembly(rawAssembly));
                List<Type> types = RocketHelper.GetTypesFromInterface(assembly, "IRocketPlugin").FindAll(x => !x.IsAbstract);

                if (types.Count == 1)
                {
                    Logging.Logger.Log("Reloading " + assembly.GetName().Name + " from memory");
                    GameObject plugin = new GameObject(types[0].Name, types[0]);
                    Object.DontDestroyOnLoad(plugin);
                    plugins.Add(plugin);
                }
                else
                {
                    Logging.Logger.LogError("Invalid or outdated plugin assembly: " + Path.GetFileName(dllPath));
                }
            }
            catch (Exception ex)
            {
                Logging.Logger.LogException(ex, "Could not reload plugin assembly: " + pluginName);
            }
        }

        private static Dictionary<AssemblyName, string> FindAssembliesInDirectory(string directory)
        {
            Dictionary<AssemblyName, string> l = new Dictionary<AssemblyName, string>();
            IEnumerable<FileInfo> libraries = new DirectoryInfo(directory).GetFiles("*.dll", SearchOption.AllDirectories);
            foreach (FileInfo library in libraries)
            {
                try
                {
                    AssemblyName name = AssemblyName.GetAssemblyName(library.FullName);
                    l.Add(name, library.FullName);
                }
                catch (Exception ex)
                {
                    Logging.Logger.LogError(ex, "Could not read assembly info: " + library.Name);
                }
            }
            return l;
        }

        public static List<Assembly> LoadAssembliesFromDirectory(string directory, string extension = "*.dll")
        {
            List<Assembly> assemblies = new List<Assembly>();
            IEnumerable<FileInfo> pluginsLibraries = new DirectoryInfo(directory).GetFiles(extension, SearchOption.TopDirectoryOnly);

            foreach (FileInfo library in pluginsLibraries)
            {
                try
                {
                    byte[] rawAssembly = File.ReadAllBytes(library.FullName);
                    Assembly assembly = Assembly.Load(ModifyAssembly(rawAssembly));

                    List<Type> types = RocketHelper.GetTypesFromInterface(assembly, "IRocketPlugin").FindAll(x => !x.IsAbstract);

                    if (types.Count == 1)
                    {
                        Logging.Logger.Log("Loading " + assembly.GetName().Name + " from memory");
                        assemblies.Add(assembly);
                    }
                    else
                    {
                        Logging.Logger.LogError("Invalid or outdated plugin assembly: " + assembly.GetName().Name);
                    }
                }
                catch (Exception ex)
                {
                    Logging.Logger.LogException(ex, "Could not load plugin assembly: " + library.Name);
                }
            }
            return assemblies;
        }

        private static byte[] ModifyAssembly(byte[] rawAssembly)
        {
            var image = PEImage.FromBytes(rawAssembly);
            var metadata = image.DotNetDirectory != null ? image.DotNetDirectory.Metadata : null;
            if (metadata == null)
                return rawAssembly;

            var tablesStream = metadata.GetStream<TablesStream>();
            var oldStringsStream = metadata.GetStream<StringsStream>();

            ref var assemblyRow = ref tablesStream
                .GetTable<AssemblyDefinitionRow>(TableIndex.Assembly)
                .GetRowRef(1);

            string originalName = oldStringsStream.GetStringByIndex(assemblyRow.Name);

            if (IsBlacklisted(originalName))
                return rawAssembly;

            string newName = originalName + "_" + (++assemblyIdCounter);

            assemblyRow.Name = oldStringsStream.GetPhysicalSize();

            using (var output = new MemoryStream())
            {
                var writer = new BinaryStreamWriter(output);

                writer.WriteBytes(oldStringsStream.CreateReader().ReadToEnd());
                writer.WriteBytes(Encoding.UTF8.GetBytes(newName));
                writer.WriteByte(0);
                writer.Align(4);

                var newStringsStream = new SerializedStringsStream(output.ToArray());
                tablesStream.StringIndexSize = newStringsStream.IndexSize;
                metadata.Streams[metadata.Streams.IndexOf(oldStringsStream)] = newStringsStream;

                var builder = new ManagedPEFileBuilder();
                output.SetLength(0);
                builder.CreateFile(image).Write(output);

                return output.ToArray();
            }
        }

        private static bool IsBlacklisted(string assemblyName)
        {
            return blacklistEntries?.Contains(assemblyName) ?? false;
        }

        private static void LoadBlacklist()
        {
            string path = BlacklistFileName;

            if (!File.Exists(path))
            {
                Logging.Logger.LogWarning($"[Blacklist] {BlacklistFileName} not found, creating default at {path}");
                File.WriteAllText(path, "ImperialPluginsLoader, Uconomy");
            }

            blacklistEntries = new HashSet<string>(
                File.ReadAllText(path)
                    .Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(e => e.Trim())
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .Select(e => e.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? e.Substring(0, e.Length - 4) : e),
                StringComparer.OrdinalIgnoreCase);

            Logging.Logger.Log($"[Blacklist] Loaded from: {path}");
            Logging.Logger.Log($"[Blacklist] Entries: {string.Join(", ", blacklistEntries)}");
        }
    }
}
