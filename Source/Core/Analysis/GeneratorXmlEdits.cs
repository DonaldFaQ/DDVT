using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DDVT.Toolset.Core.Analysis;

internal static class GeneratorXmlEdits
{
    // Keep the remaining Dolby XML intact and stream large frame-based documents.
    internal static Task RemoveL2TrimsAsync(string input, string output, int[] targetIds, CancellationToken token) =>
        Task.Run(() =>
        {
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            using var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
            reader.Read();
            while (!reader.EOF)
            {
                token.ThrowIfCancellationRequested();
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Level2")
                {
                    var element = (XElement)XNode.ReadFrom(reader);
                    string? id = element.Elements().FirstOrDefault(e => e.Name.LocalName == "TID")?.Value;
                    if (!int.TryParse(id, out int target) || !targetIds.Contains(target)) element.WriteTo(writer);
                    continue;
                }
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                        if (reader.HasAttributes) { writer.WriteAttributes(reader, true); reader.MoveToElement(); }
                        if (reader.IsEmptyElement) writer.WriteEndElement();
                        break;
                    case XmlNodeType.EndElement: writer.WriteFullEndElement(); break;
                    case XmlNodeType.Text: writer.WriteString(reader.Value); break;
                    case XmlNodeType.CDATA: writer.WriteCData(reader.Value); break;
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace: writer.WriteWhitespace(reader.Value); break;
                    case XmlNodeType.Comment: writer.WriteComment(reader.Value); break;
                    case XmlNodeType.ProcessingInstruction: writer.WriteProcessingInstruction(reader.Name, reader.Value); break;
                }
                reader.Read();
            }
        }, token);
}
