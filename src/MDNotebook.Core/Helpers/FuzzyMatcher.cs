namespace Com.MdNotebook.Core.Helpers;

/// <summary>
/// 輕量模糊比對：支援子序列比對並回傳分數，分數越高代表越貼近。
/// 用於快速切換器與指令面板的排序。
/// </summary>
public static class FuzzyMatcher
{
    public static bool IsMatch(string? query, string? text)
    {
        return Score(query, text) >= 0;
    }

    /// <summary>
    /// 回傳比對分數；-1 表示不符合。空查詢一律回傳 0。
    /// 連續命中、開頭命中與單字開頭命中會獲得較高分數。
    /// </summary>
    public static int Score(string? query, string? text)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 0;
        }

        if (string.IsNullOrEmpty(text))
        {
            return -1;
        }

        var q = query.Trim();
        var score = 0;
        var textIndex = 0;
        var previousMatch = -2;

        for (var qi = 0; qi < q.Length; qi++)
        {
            var qc = char.ToLowerInvariant(q[qi]);
            var found = -1;

            for (var ti = textIndex; ti < text.Length; ti++)
            {
                if (char.ToLowerInvariant(text[ti]) != qc)
                {
                    continue;
                }

                found = ti;
                break;
            }

            if (found < 0)
            {
                return -1;
            }

            score += 10;

            if (found == previousMatch + 1)
            {
                score += 12;
            }

            if (found == 0 || text[found - 1] is ' ' or '/' or '\\' or '-' or '_' or '.')
            {
                score += 18;
            }

            if (found < textIndex)
            {
                score -= 5;
            }

            previousMatch = found;
            textIndex = found + 1;
        }

        // 越短的目標通常越精準。
        score -= Math.Min(text.Length / 4, 12);
        return score;
    }
}
