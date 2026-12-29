using System.Buffers.Binary;
using System.Text;
using AtlusScriptLibrary.MessageScriptLanguage;
using AtlusScriptLibrary.Common.Text.Encodings;

namespace Thieves.Answers;

internal static partial class Dialogue
{
    private static Encoding encoding = null!;

    public static void Initialize(string directory)
    {
        AtlusEncoding.SetCharsetDirectory(directory);
        encoding = AtlusEncoding.Persona5RoyalEFIGS;
    }

    public static byte[]? Generate(string relative, byte[] voiced, byte[]? sheet)
    {
        bool flow = Path.GetExtension(relative).Equals(".bf", StringComparison.OrdinalIgnoreCase);
        var patch = Parse(voiced, flow);
        var result = Apply(patch, relative, voiced, sheet);
        if (result != null && Fingerprint(Parse(result, flow)) != Fingerprint(patch))
            throw new InvalidDataException("Unexpected dialogue or voice cue change during serialization.");
        return result;
    }

    private static byte[] Serialize(MessageScript patch, byte[] source, bool flow)
    {
        using var stream = patch.ToStream();
        stream.Position = 0;
        using var data = new MemoryStream();
        stream.CopyTo(data);
        byte[] message = data.ToArray();
        return flow ? ReplaceMessage(source, message) : message;
    }

    private static MessageScript Parse(byte[] bytes, bool flow)
    {
        using var input = flow ? MessageSection(bytes) : new MemoryStream(bytes, writable: false);
        return MessageScript.FromStream(input, FormatVersion.Version1BigEndian, encoding, false);
    }

    private static int Number(byte[] bytes, int at) =>
        BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at, 4));

    private static int MessageHeader(byte[] bytes)
    {
        if (bytes.Length < 32 || !bytes.AsSpan(8,4).SequenceEqual("FLW0"u8))
            throw new InvalidDataException("Invalid flow file");
        int count = Number(bytes,16);
        if (count is < 1 or > 32) throw new InvalidDataException("Invalid flow section count");
        for (int p = 32; p < 32 + 16 * count; p += 16)
            if (Number(bytes,p) == 3 && Number(bytes,p+4) == 1)
                return p;
        throw new InvalidDataException("Missing embedded messages");
    }

    private static MemoryStream MessageSection(byte[] bytes)
    {
        int section = MessageHeader(bytes);
        return new MemoryStream(bytes, Number(bytes,section+12), Number(bytes,section+8), false);
    }

    private static byte[] ReplaceMessage(byte[] source, byte[] message)
    {
        // Keep the voice mod's flow bytecode. Only section 3 changes size.
        int section = MessageHeader(source);
        int start = Number(source,section+12);
        int oldSize = Number(source,section+8);
        int delta = message.Length - oldSize;
        byte[] result = new byte[checked(source.Length + delta)];
        source.AsSpan(0,start).CopyTo(result);
        message.CopyTo(result,start);
        source.AsSpan(start + oldSize).CopyTo(result.AsSpan(start + oldSize + delta));
        void Put(int offset, int value) => BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(offset,4), value);
        Put(4,result.Length);
        Put(section+8,message.Length);
        for (int p = 32; p < 32 + 16 * Number(source,16); p += 16)
        {
            int offset = Number(source, p+12);
            if (offset > start) Put(p+12,checked(offset + delta));
        }
        return result;
    }

    private static string Fingerprint(MessageScript script) =>
        string.Join("\n", script.Dialogs.Select(d => d.Name + ":" +
            string.Join("|", d.Lines.Select(l => string.Join("~", l.Tokens.Select(Key))))));

    private static string Key(Token token) => token switch
    {
        StringToken s => "S:" + s.Value,
        FunctionToken f => $"F:{f.FunctionTableIndex}:{f.FunctionIndex}:{f.UseIdentifierByte}:{string.Join(",", f.Arguments)}",
        NewLineToken => "N",
        CodePointToken c => "B:" + Convert.ToHexString(c.Bytes.ToArray()),
        _ => throw new InvalidDataException("Unsupported message control")
    };
}
