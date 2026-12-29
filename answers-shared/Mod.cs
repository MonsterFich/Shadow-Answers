using CriFs.V2.Hook.Interfaces;
using Reloaded.Mod.Interfaces;
using Reloaded.Mod.Interfaces.Internal;
using System.Runtime.Loader;
using System.Drawing;

namespace Thieves.Answers;

public sealed partial class Mod : IMod
{
    public void Start(IModLoaderV1 loader)
    {
        try
        {
            if (!loader.GetController<ICriFsRedirectorApi>().TryGetTarget(out var cri))
                throw new InvalidOperationException("CRI FileSystem V2 Hook is unavailable.");

            var mods = (IModLoader)loader;
            var directory = mods.GetModConfigDirectory(ModId);
            var library = mods.GetDirectoryForModId("reloaded.universal.fileemulationframework.bmd");
            LoadCodec(library);
            var generated = Path.Combine(directory, "Generated");
            var build = Prepare(mods, cri, generated, library);
            cri.AddBindCallback(context =>
            {
                try
                {
                    var files = build(context);
                    Bind(context, files);
                    loader.GetLogger().PrintMessage($"[{Title}] {files.Count} local overrides ready.", Color.LightGreen);
                }
                catch (Exception ex)
                {
                    loader.GetLogger().PrintMessage($"[{Title}] Local patch unavailable: " + ex.GetBaseException().Message, Color.OrangeRed);
                }
            });
        }
        catch (Exception ex)
        {
            loader.GetLogger().PrintMessage($"[{Title}] Local patch unavailable: " + ex.GetBaseException().Message, Color.OrangeRed);
        }
    }

    private delegate IReadOnlyDictionary<string, string> BuildOverrides(ICriFsRedirectorApi.BindContext context);

    internal static void Bind(ICriFsRedirectorApi.BindContext context, IReadOnlyDictionary<string, string> files)
    {
        foreach (var (relativePath, file) in files)
        {
            // CRI binds the last registered file for each route under R2.
            var key = Path.Combine("R2", relativePath);
            if (!context.RelativePathToFileMap.TryGetValue(key, out var entries))
                context.RelativePathToFileMap[key] = entries = [];
            entries.Add(new ICriFsRedirectorApi.BindFileInfo
            {
                FullPath = file, LastWriteTime = File.GetLastWriteTime(file), ModId = ModId
            });
        }
    }

    // Reuse the codec from the installed BMD emulator in this mod's load context.
    private static void LoadCodec(string directory)
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(Mod).Assembly)!;
        foreach (string name in new[] { "Antlr4.Runtime", "AtlusScriptLibrary" })
            if (!context.Assemblies.Any(a => a.GetName().Name == name))
                context.LoadFromAssemblyPath(Path.Combine(directory, name + ".dll"));
    }

    public void StartEx(IModLoaderV1 loader, IModConfigV1 config) => Start(loader);
    public Action Disposing => Unload;
    public bool CanUnload() => false;
    public bool CanSuspend() => false;
    public void Suspend() { }
    public void Resume() { }
    public void Unload() { }
}
