using System.Text.Json;
using AtlusScriptLibrary.FlowScriptLanguage;
using AtlusScriptLibrary.FlowScriptLanguage.BinaryModel;
using AtlusScriptLibrary.MessageScriptLanguage;
using CriFs.V2.Hook.Interfaces;
using CriFsV2Lib.Definitions;
using Reloaded.Mod.Interfaces;

namespace Thieves.Answers;

public sealed partial class Mod
{
    internal const string ModId = "p5r.local.shadowanswers";
    private const string Title = "Shadow Answers";

    private static BuildOverrides Prepare(IModLoader mods, ICriFsRedirectorApi cri, string directory, string library)
    {
        var game = Path.GetDirectoryName(mods.GetAppConfig().AppLocation)!;
        var english = Path.Combine(game, "CPK", "EN.CPK");
        // Only active overrides are present at bind time. Re-evaluate them on each rebind.
        return context => new LocalPatch(directory, library).Build(english, cri.GetCriFsLib(), context);
    }
}

internal sealed partial class LocalPatch
{
    public IReadOnlyDictionary<string, string> Build(string english, ICriFsLib cri, ICriFsRedirectorApi.BindContext context)
    {
        using var stream = File.OpenRead(english);
        using var reader = cri.CreateCpkReader(stream, ownsStream: false);
        var types = new HashSet<string>();
        foreach (var entry in reader.GetFiles())
        {
            var name = entry.FileName;
            if (!string.Equals(entry.Directory, "BATTLE/TALK", StringComparison.OrdinalIgnoreCase) ||
                !name.StartsWith("TALK_", StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(".BF", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("_EN.BF", StringComparison.OrdinalIgnoreCase)) continue;
            if (!types.Add(name.Substring(5, 2))) throw new InvalidDataException("Duplicate talk type: " + name);
            var route = Path.Combine("BATTLE", "TALK", name);
            var key = Path.Combine("R2", route);
            // Preserve the winning mod's script and voice cues, even for a partial replacement.
            if (context.RelativePathToFileMap.TryGetValue(key, out var entries) &&
                entries.LastOrDefault(e => e.ModId != Mod.ModId).FullPath is { } path)
            {
                Generate(route, File.ReadAllBytes(path), null);
            }
            else
            {
                using var original = reader.ExtractFile(entry);
                Generate(route, original.Span.ToArray(), null);
            }
        }
        if (types.Count != 11) throw new InvalidDataException($"Expected 11 Shadow scripts, found {types.Count}.");
        return files;
    }
}

internal static partial class Dialogue
{
    private static readonly Dictionary<string,string[]> ShadowMasks = ReadMasks();

    private const int FirstSelection = 5;
    private const int PromptStride = 18;
    private const int PromptCount = 24;

    // Each prompt has three hex digits, one per displayed option. Bits are G, I, T, U.
    // Only the numeric decisions extracted from the game's scripts are embedded.
    private static Dictionary<string,string[]> ReadMasks()
    {
        using var stream = typeof(Dialogue).Assembly.GetManifestResourceStream("ShadowHints.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string[]>>(stream)!;
    }

    private static byte[] Apply(MessageScript script, string route, byte[] source, byte[]? sheet)
    {
        var file = Path.GetFileName(route);
        var masks = ShadowMasks[file.Substring(5, 2)];
        if (masks.Length != PromptCount) throw new InvalidDataException("Unexpected negotiation question count");
        int firstCopy = script.Dialogs.Count;
        // The game stores Timid, Irritable, Upbeat, Gloomy in that order.
        // The extracted outcome table uses G, I, T, U as bits 0 to 3.
        ReadOnlySpan<int> personalityBits = [4, 2, 8, 1];
        for (int i = 0; i < PromptCount; i++)
        {
            int id = FirstSelection + PromptStride * i;
            string tag = i < 8 ? $"_CHAT_FQ_{i+1:00}" : $"_CHAT_SQ_{i-7:00}";
            if (script.Dialogs[id] is not SelectionDialog selection ||
                !selection.Name.EndsWith(tag, StringComparison.Ordinal) || selection.Lines.Count != 3)
                throw new InvalidDataException($"Unexpected negotiation prompt at {id}");

            foreach (int bit in personalityBits)
                script.Dialogs.Add(MarkReplies(selection, masks[i], bit, i));
        }

        return RouteSelections(source, script, firstCopy);
    }

    private static SelectionDialog MarkReplies(SelectionDialog selection, string masks, int bit, int prompt)
    {
        var copy = new SelectionDialog($"ShadowHint_{bit}_{prompt:00}", selection.Pattern);
        for (int j = 0; j < 3; j++)
        {
            var tokens = selection.Lines[j].Tokens.ToList();
            copy.Options.Add(new TokenText(tokens));
            if ((Convert.ToInt32(masks[j].ToString(), 16) & bit) == 0) continue;
            int end = tokens.FindLastIndex(t => t is StringToken);
            if (end < 0) throw new InvalidDataException($"Empty answer in {selection.Name}");
            var text = (StringToken)tokens[end];
            tokens[end] = new StringToken(text.Value + "*");
        }
        return copy;
    }

    private static byte[] RouteSelections(byte[] source, MessageScript script, int firstCopy)
    {
        using var input = new MemoryStream(source, writable: false);
        var flow = FlowScriptBinary.FromStream(input);
        var code = flow.TextSection.ToList();
        var jumps = flow.JumpLabelSection.ToArray();
        var procedures = flow.ProcedureLabelSection.ToArray();
        var sites = new List<int>();
        // SEL takes a dialog ID. Change only its argument, leaving the original
        // question ID in its local so the reaction and voice code use the same IDs.
        foreach (var (procedure, question) in new[] { (59, 124), (82, 182) })
        {
            int start = procedures[procedure].InstructionIndex;
            int end = procedures[procedure + 1].InstructionIndex;
            int site = Enumerable.Range(start, end - start - 1).Single(i =>
                code[i].Opcode == Opcode.PUSHLIX && code[i].OperandUShort == question &&
                code[i+1].Opcode == Opcode.COMM && code[i+1].OperandUShort == 0x24);
            sites.Add(site);
        }

        foreach (int site in sites.OrderDescending())
        {
            // FlowScript pops the left operand first. The new ID is
            // firstCopy + ((original ID - 5) / 18) * 4 + personality.
            BinaryInstruction[] replacement = [
                Op(Opcode.PUSHIS, firstCopy), Op(Opcode.PUSHLIX, 7), Op(Opcode.ADD),
                Op(Opcode.PUSHIS, 4),
                Op(Opcode.PUSHIS, PromptStride), Op(Opcode.PUSHIS, FirstSelection),
                code[site], Op(Opcode.SUB), Op(Opcode.DIV), Op(Opcode.MUL), Op(Opcode.ADD)
            ];
            code.RemoveAt(site);
            code.InsertRange(site, replacement);
            foreach (var table in new[] { procedures, jumps })
                for (int i = 0; i < table.Length; i++)
                    if (table[i].InstructionIndex > site)
                        table[i].InstructionIndex += replacement.Length - 1;
        }
        var builder = new FlowScriptBinaryBuilder(flow.FormatVersion);
        builder.SetUserId(flow.Header.UserId);
        builder.SetProcedureLabelSection(procedures);
        builder.SetJumpLabelSection(jumps);
        builder.SetTextSection(code);
        builder.SetMessageScriptSection(script);
        builder.SetStringSection(flow.StringSection);
        using var output = new MemoryStream();
        builder.Build().ToStream(output, true);
        return output.ToArray();
    }

    private static BinaryInstruction Op(Opcode opcode, int value = 0)
    {
        return new BinaryInstruction { Opcode = opcode, OperandUShort = checked((ushort)value) };
    }
}
