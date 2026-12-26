using System.Text;
using Game.StoryDsl;

namespace Game.Tools.StoryXml;

public static class StoryXmlConverterCommand
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 1 && args[0] is "--help" or "-h")
        {
            WriteUsage(output);
            return 0;
        }
        var compose = args.Length > 0 && args[0] == "--compose";
        if (compose ? args.Length != 3 : args.Length is < 1 or > 2)
        {
            WriteUsage(error);
            return 1;
        }

        try
        {
            if (compose)
            {
                SourceComposition.Run(args[1], args[2]);
                output.WriteLine($"已输出转换结果和来源记录：{args[2]}");
                return 0;
            }
            var inputPath = Path.GetFullPath(args[0]);
            var source = LegacyStoryXmlConverter.Convert(File.ReadAllText(inputPath), inputPath);
            var outputPath = WriteOutput(inputPath, args.Length == 2 ? Path.GetFullPath(args[1]) : null, source);
            output.WriteLine($"{inputPath} -> {outputPath}");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                         FormatException or StoryCompilationException or ArgumentException or
                                         System.Text.Json.JsonException or System.Xml.XmlException)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string WriteOutput(string inputPath, string? explicitOutputPath, string source)
    {
        var bytes = new UTF8Encoding(false, true).GetBytes(source);
        var defaultBase = Path.Combine(Path.GetDirectoryName(inputPath)!, Path.GetFileNameWithoutExtension(inputPath) + ".converted");
        var outputPath = explicitOutputPath ?? $"{defaultBase}.story";
        for (var suffix = 2; ; suffix++)
        {
            FileStream stream;
            try
            {
                stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (Exception exception) when (explicitOutputPath is null &&
                                              exception is IOException or UnauthorizedAccessException &&
                                              Path.Exists(outputPath))
            {
                outputPath = $"{defaultBase}-{suffix}.story";
                continue;
            }

            try
            {
                using (stream)
                {
                    stream.Write(bytes);
                }
            }
            catch
            {
                File.Delete(outputPath);
                throw;
            }
            return outputPath;
        }
    }

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("用法 dotnet run --project tools/StoryXmlConverter -- <input.xml> [output.story]");
        writer.WriteLine("按清单裁决：dotnet run --project tools/StoryXmlConverter -- --compose <plan.json> <新目录>");
        writer.WriteLine("省略输出路径时自动选用 <input>.converted.story 或递增编号的可用文件名。");
        writer.WriteLine("指定的输出路径须可供新建文件，转换结果通过剧情编译器校验后写入。");
    }
}
