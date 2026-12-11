using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Source2MapCompiler;

// the program the user wants run after a compile, with its vars filled in
internal static class PostCompileTask
{
    // null when the task is empty
    public static ProcessStartInfo? StartInfo(string task, string vmap, string vpk, string mapName)
    {
        // vars are filled in after splitting so a path with spaces stays one argument
        var parts = Split(task).Select(part => part.Replace("{vmap}", vmap).Replace("{vpk}", vpk).Replace("{mapname}", mapName)).ToList();

        if (parts.Count == 0)
        {
            return null;
        }

        var info = new ProcessStartInfo(parts[0])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(parts[0]) ?? "",
        };

        foreach (var argument in parts.Skip(1))
        {
            info.ArgumentList.Add(argument);
        }

        return info;
    }

    // splits on spaces.. anything between ' ' stays together
    private static List<string> Split(string task)
    {
        List<string> parts = [];
        var part = new StringBuilder();
        var quoted = false;
        var inPart = false;

        foreach (var c in task)
        {
            if (c == '\'')
            {
                quoted = !quoted;
                inPart = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (inPart)
                {
                    parts.Add(part.ToString());
                    part.Clear();
                    inPart = false;
                }
            }
            else
            {
                part.Append(c);
                inPart = true;
            }
        }

        if (inPart)
        {
            parts.Add(part.ToString());
        }

        return parts;
    }
}
