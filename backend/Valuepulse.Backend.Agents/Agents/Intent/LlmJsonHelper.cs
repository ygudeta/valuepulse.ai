using System.Text.RegularExpressions;

public static class LlmJsonHelper
{
    //public static string ExtractJsonBlock(string content)
    //{
    //    if (string.IsNullOrWhiteSpace(content))
    //        return string.Empty;

    //    int start = content.IndexOf('{');
    //    int end = content.LastIndexOf('}');

    //    if (start == -1 || end == -1 || end <= start)
    //        return string.Empty;

    //    return content.Substring(start, end - start + 1);
    //}

    
    public static string ExtractJsonBlock(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        // Find the first occurrence of either a '{' or a '['.
        int firstBrace = content.IndexOf('{');
        int firstBracket = content.IndexOf('[');

        int startIndex;

        if (firstBrace == -1) // No '{' found
        {
            startIndex = firstBracket;
        }
        else if (firstBracket == -1) // No '[' found
        {
            startIndex = firstBrace;
        }
        else // Both were found
        {
            // Use the one that appears first in the string.
            startIndex = Math.Min(firstBrace, firstBracket);
        }

        // If neither an opening brace nor a bracket was found, there's no JSON.
        if (startIndex == -1)
        {
            return string.Empty;
        }

        // Determine the corresponding closing character based on the opening one.
        char openingChar = content[startIndex];
        char closingChar = (openingChar == '{') ? '}' : ']';

        // Find the last occurrence of the corresponding closing character.
        int endIndex = content.LastIndexOf(closingChar);

        // If a corresponding closing character wasn't found, or is in the wrong place, the string is malformed.
        if (endIndex == -1 || endIndex < startIndex)
        {
            return string.Empty;
        }

        // Return the substring that represents the complete, outermost JSON block.
        return content.Substring(startIndex, endIndex - startIndex + 1);
    }

    /// <summary>
    /// Every balanced top-level JSON object in the text, in order (strings and escapes respected). A model sometimes
    /// answers, then writes "Correction:" and a second object; callers can then prefer the last valid one.
    /// </summary>
    public static List<string> JsonObjects(string content)
    {
        var found = new List<string>();
        if (string.IsNullOrEmpty(content)) return found;
        int depth = 0, start = -1;
        bool inString = false, escaped = false;
        for (int i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"' && depth > 0) { inString = true; continue; }
            if (c == '{') { if (depth++ == 0) start = i; }
            else if (c == '}' && depth > 0 && --depth == 0 && start >= 0)
            {
                found.Add(content.Substring(start, i - start + 1));
                start = -1;
            }
        }
        return found;
    }

    public static string DashboardExtractJsonBlock(string rawResponse)
    {
        if (string.IsNullOrWhiteSpace(rawResponse))
            return string.Empty;

        // Step 1: Remove markdown fences like ```json ... ```
        string cleaned = Regex.Replace(rawResponse, @"^```json\s*|^```\s*|```$", "", RegexOptions.IgnoreCase | RegexOptions.Multiline).Trim();

        // Step 2: Find the first JSON object or array
        int startIndex = cleaned.IndexOfAny(new[] { '{', '[' });
        if (startIndex == -1)
            return string.Empty;

        cleaned = cleaned.Substring(startIndex);

        // Step 3: Optionally trim anything after the last matching } or ]
        int lastCurly = cleaned.LastIndexOf('}');
        int lastSquare = cleaned.LastIndexOf(']');
        int lastIndex = Math.Max(lastCurly, lastSquare);
        if (lastIndex != -1 && lastIndex + 1 <= cleaned.Length)
        {
            cleaned = cleaned.Substring(0, lastIndex + 1);
        }

        return cleaned.Trim();
    }
}

