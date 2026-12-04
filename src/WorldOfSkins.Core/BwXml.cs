using System.Text;

namespace WorldOfSkins.Core;

/// <summary>An element of a <see cref="BwXml"/> file: a name, a text value, and child elements.</summary>
public sealed class BwElement(string name)
{
    public string Name { get; set; } = name;

    /// <summary>The value of the element, without the white space around it.</summary>
    public string Text { get; set; } = "";

    public List<BwElement> Children { get; } = [];

    public BwElement? Child(string name) => Children.FirstOrDefault(c => c.Name == name);
    public IEnumerable<BwElement> All(string name) => Children.Where(c => c.Name == name);
    public string ChildText(string name) => Child(name)?.Text ?? "";

    public BwElement Add(string name, string text = "")
    {
        var child = new BwElement(name) { Text = text };
        Children.Add(child);
        return child;
    }

    public BwElement Clone()
    {
        var copy = new BwElement(Name) { Text = Text };
        foreach (var child in Children) copy.Children.Add(child.Clone());
        return copy;
    }
}

/// <summary>
/// The XML dialect of the game's model description files (<c>.visual</c>, <c>.model</c>, <c>.mfm</c>): elements
/// without attributes, values set off by tabs, one element per line. A file that is read and written back without
/// a change keeps its bytes.
/// </summary>
public sealed class BwXml
{
    public BwElement Root { get; private set; } = new("root");
    public string NewLine { get; set; } = "\n";
    public bool ByteOrderMark { get; set; }
    public bool EndsWithNewLine { get; set; } = true;

    public static BwXml Load(string path) => Parse(File.ReadAllBytes(path));

    public static BwXml Parse(ReadOnlySpan<byte> file)
    {
        bool mark = file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF;
        string text = Encoding.UTF8.GetString(mark ? file[3..] : file);
        var document = new BwXml
        {
            ByteOrderMark = mark,
            NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n",
            EndsWithNewLine = text.EndsWith('\n'),
        };
        int position = 0;
        var root = ReadElement(text, ref position, 0) ?? throw new InvalidDataException("The file has no root element.");
        document.Root = root;
        return document;
    }

    private static BwElement? ReadElement(string text, ref int position, int depth)
    {
        if (depth > 256) throw new InvalidDataException("The elements of the file are nested too deep.");
        int open = text.IndexOf('<', position);
        if (open < 0) return null;
        int close = text.IndexOf('>', open);
        if (close < 0) throw new InvalidDataException("An element of the file is not closed.");
        string tag = text[(open + 1)..close];
        if (tag.StartsWith('/') || tag.StartsWith('?') || tag.StartsWith('!')) throw new InvalidDataException("The file is not a model description.");
        position = close + 1;
        if (tag.EndsWith('/')) return new BwElement(tag[..^1].Trim());

        var element = new BwElement(tag.Trim());
        var value = new StringBuilder();
        while (true)
        {
            int next = text.IndexOf('<', position);
            if (next < 0) throw new InvalidDataException($"The element {element.Name} has no end.");
            value.Append(text, position, next - position);
            if (next + 1 < text.Length && text[next + 1] == '/')
            {
                int end = text.IndexOf('>', next);
                if (end < 0 || text[(next + 2)..end].Trim() != element.Name) throw new InvalidDataException($"The element {element.Name} is closed by another name.");
                position = end + 1;
                break;
            }
            position = next;
            element.Children.Add(ReadElement(text, ref position, depth + 1)!);
        }
        element.Text = value.ToString().Trim();
        return element;
    }

    public byte[] ToArray()
    {
        var text = new StringBuilder();
        Write(text, Root, 0);
        if (!EndsWithNewLine && text.Length >= NewLine.Length) text.Length -= NewLine.Length;
        var body = Encoding.UTF8.GetBytes(text.ToString());
        return ByteOrderMark ? [0xEF, 0xBB, 0xBF, .. body] : body;
    }

    private void Write(StringBuilder text, BwElement element, int depth)
    {
        text.Append('\t', depth);
        if (element.Children.Count == 0)
        {
            if (element.Text.Length == 0) text.Append('<').Append(element.Name).Append(" />");
            else text.Append('<').Append(element.Name).Append(">\t").Append(element.Text).Append("\t</").Append(element.Name).Append('>');
            text.Append(NewLine);
            return;
        }
        text.Append('<').Append(element.Name).Append('>');
        if (element.Text.Length > 0) text.Append('\t').Append(element.Text);
        text.Append(NewLine);
        foreach (var child in element.Children) Write(text, child, depth + 1);
        text.Append('\t', depth).Append("</").Append(element.Name).Append('>').Append(NewLine);
    }
}
