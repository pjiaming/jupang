using System;

namespace Jupang
{
    public enum TranslationTarget { Automatic, SimplifiedChinese, English, Japanese, Korean, French, German, Spanish, Russian }

    internal static class TranslationLanguages
    {
        internal static string Name(TranslationTarget target)
        {
            switch (target)
            {
                case TranslationTarget.Automatic: return "中英互译";
                case TranslationTarget.SimplifiedChinese: return "中文（简体）";
                case TranslationTarget.English: return "英语";
                case TranslationTarget.Japanese: return "日语";
                case TranslationTarget.Korean: return "韩语";
                case TranslationTarget.French: return "法语";
                case TranslationTarget.German: return "德语";
                case TranslationTarget.Spanish: return "西班牙语";
                case TranslationTarget.Russian: return "俄语";
                default: throw new ArgumentOutOfRangeException("target");
            }
        }
    }
}
