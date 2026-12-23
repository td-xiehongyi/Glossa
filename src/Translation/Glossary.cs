using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public sealed class GlossaryEntry {
    public string English { get; set; }
    public string Chinese { get; set; }
}

public sealed class GlossaryMatch {
    public int Start, Length;
    public string Original, Translation;
    public bool Personal;
}

public static class Glossary {
    static string Field(string value, bool english) {
        if (String.IsNullOrWhiteSpace(value) || value.Any(c => Char.IsControl(c) || c=='\u2028' || c=='\u2029'))
            throw new InvalidDataException("请填写单行英文术语和中文译法。");
        value = Regex.Replace(value.Trim(), @"\s+", " ");
        if (value.Length > 80) throw new InvalidDataException("英文术语和中文译法各限 80 个字符。");
        if (english && !Regex.IsMatch(value, "[a-zA-Z]")) throw new InvalidDataException("英文术语需包含英文字母。");
        if (!english && !Regex.IsMatch(value, @"[\u3400-\u9fff]")) throw new InvalidDataException("中文译法需包含汉字。");
        return value;
    }

    static List<GlossaryEntry> Validate(IEnumerable<GlossaryEntry> entries) {
        if (entries == null) throw new InvalidDataException("个人术语列表为空值。");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GlossaryEntry>();
        foreach (var entry in entries) {
            if (entry == null) throw new InvalidDataException("术语列表含有空记录。");
            string english = Field(entry.English, true);
            if (!seen.Add(english)) throw new InvalidDataException("这个英文术语已存在，请编辑原词条。");
            result.Add(new GlossaryEntry { English = english, Chinese = Field(entry.Chinese, false) });
        }
        return result;
    }

    public static List<GlossaryEntry> Load(string path) {
        string json;
        try { json = File.ReadAllText(path, new UTF8Encoding(false, true)); }
        catch (FileNotFoundException) { return new List<GlossaryEntry>(); }
        catch (DirectoryNotFoundException) { return new List<GlossaryEntry>(); }
        catch (Exception ex) { throw new IOException("无法读取个人术语，请检查文件和访问权限。", ex); }
        try { return Validate(new JavaScriptSerializer().Deserialize<List<GlossaryEntry>>(json)); }
        catch (Exception ex) { throw new InvalidDataException("个人术语文件格式有误，请先备份并修复原文件。", ex); }
    }

    public static void Save(string path, IEnumerable<GlossaryEntry> entries) { SaveEntries(path, entries); }
    internal static List<GlossaryEntry> SaveEntries(string path, IEnumerable<GlossaryEntry> entries) {
        var items = Validate(entries);
        // Never overwrite a broken glossary with an empty list after a failed read.
        Load(path);
        try {
            AtomicFile.Save(Path.GetFullPath(path), new JavaScriptSerializer().Serialize(items));
            return items;
        } catch (Exception ex) { throw new IOException("保存失败，请检查文件权限、词库大小和磁盘空间。", ex); }
    }

    internal static bool CanSavePair(string english, string chinese) {
        try { Field(english, true); Field(chinese, false); return true; }
        catch (InvalidDataException) { return false; }
    }

    internal static bool Upsert(string path, string english, string chinese) {
        string en = Field(english, true), zh = Field(chinese, false);
        var items = Load(path);
        int index = items.FindIndex(x => String.Equals(x.English, en, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) {
            items[index] = new GlossaryEntry { English = en, Chinese = zh };
            SaveEntries(path, items);
            return false;
        }
        items.Add(new GlossaryEntry { English = en, Chinese = zh });
        SaveEntries(path, items);
        return true;
    }

    static List<string> SplitCsvLine(string line) {
        var fields = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++) {
            char c = line[i];
            if (quoted) {
                if (c == '"') {
                    if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                    else quoted = false;
                } else current.Append(c);
            } else {
                if (c == ',' || c == '\t') { fields.Add(current.ToString()); current.Clear(); }
                else if (c == '"' && current.Length == 0) quoted = true;
                else current.Append(c);
            }
        }
        if (quoted) throw new InvalidDataException("CSV 引号未闭合。");
        fields.Add(current.ToString());
        return fields;
    }

    static bool IsHeaderRow(string first, string second) {
        string a = (first ?? "").Trim().ToLowerInvariant();
        string b = (second ?? "").Trim().ToLowerInvariant();
        return (a == "english" || a == "en" || a == "term" || a == "英文" || a == "英文术语")
            && (b == "chinese" || b == "zh" || b == "translation" || b == "中文" || b == "中文译法");
    }

    internal static List<GlossaryEntry> ParseImportFile(string filePath) {
        string text;
        try { text = File.ReadAllText(filePath, new UTF8Encoding(false, true)); }
        catch (Exception ex) { throw new IOException("无法读取导入文件，请确认文件为 UTF-8 编码。", ex); }
        text = text.TrimStart('\uFEFF').Trim();
        if (text.Length == 0) throw new InvalidDataException("导入文件为空。");
        if (text[0] == '[' || filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
            try { return Validate(new JavaScriptSerializer().Deserialize<List<GlossaryEntry>>(text)); }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) { throw new InvalidDataException("JSON 术语格式有误，应为包含 English 与 Chinese 字段的数组。", ex); }
        }
        var parsed = new List<GlossaryEntry>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        bool firstNonEmpty = true;
        for (int i = 0; i < lines.Length; i++) {
            string raw = lines[i].Trim();
            if (raw.Length == 0) continue;
            var cols = SplitCsvLine(raw);
            if (cols.Count < 2) throw new InvalidDataException("第 " + (i + 1) + " 行缺少英文或中文列。");
            if (firstNonEmpty && IsHeaderRow(cols[0], cols[1])) { firstNonEmpty = false; continue; }
            firstNonEmpty = false;
            parsed.Add(new GlossaryEntry { English = cols[0], Chinese = cols[1] });
        }
        if (parsed.Count == 0) throw new InvalidDataException("文件中没有可导入的术语行。");
        return Validate(parsed);
    }

    internal static List<GlossaryEntry> MergeEntries(IEnumerable<GlossaryEntry> existing, IEnumerable<GlossaryEntry> imported,
        out int added, out int updated) {
        var result = existing == null ? new List<GlossaryEntry>() : new List<GlossaryEntry>(existing);
        added = 0; updated = 0;
        foreach (var entry in Validate(imported)) {
            int index = result.FindIndex(x => String.Equals(x.English, entry.English, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) {
                if (!String.Equals(result[index].Chinese, entry.Chinese, StringComparison.Ordinal) ||
                    !String.Equals(result[index].English, entry.English, StringComparison.Ordinal)) {
                    result[index] = entry;
                    updated++;
                }
            } else {
                result.Add(entry);
                added++;
            }
        }
        return result;
    }

    static string CsvField(string value) {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    internal static void ExportCsv(string filePath, IEnumerable<GlossaryEntry> entries) {
        var items = Validate(entries);
        var sb = new StringBuilder();
        sb.AppendLine("English,Chinese");
        foreach (var item in items) sb.AppendLine(CsvField(item.English) + "," + CsvField(item.Chinese));
        AtomicFile.Write(Path.GetFullPath(filePath), temp => File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(true)));
    }

    internal static void ExportJson(string filePath, IEnumerable<GlossaryEntry> entries) {
        var items = Validate(entries);
        AtomicFile.Save(Path.GetFullPath(filePath), new JavaScriptSerializer().Serialize(items));
    }

    enum Sense { General, Abbreviation, ModelToken, SecurityToken, Thread, Attention, Inference }
    sealed class Term {
        internal readonly string En, Zh;
        internal readonly Sense Meaning;
        internal Term(string en, string zh, Sense sense = Sense.General) { En = en; Zh = zh; Meaning = sense; }
        internal string Key(bool toChinese) { return toChinese ? En : Zh; }
    }

    // Expansions are the canonical reverse translations. Abbreviations only match in English.
    static readonly Term[] BuiltIn = {
        new Term("artificial intelligence", "人工智能"), new Term("machine learning", "机器学习"),
        new Term("deep learning", "深度学习"), new Term("large language model", "大语言模型"),
        new Term("neural network", "神经网络"), new Term("natural language processing", "自然语言处理"),
        new Term("reinforcement learning", "强化学习"), new Term("supervised learning", "监督学习"),
        new Term("unsupervised learning", "无监督学习"), new Term("training data", "训练数据"),
        new Term("training set", "训练集"), new Term("validation set", "验证集"),
        new Term("test set", "测试集"), new Term("loss function", "损失函数"),
        new Term("learning rate", "学习率"), new Term("gradient descent", "梯度下降"),
        new Term("backpropagation", "反向传播"), new Term("overfitting", "过拟合"),
        new Term("hyperparameter", "超参数"), new Term("word embedding", "词嵌入"),
        new Term("attention mechanism", "注意力机制"), new Term("self-attention", "自注意力"),
        new Term("multi-head attention", "多头注意力"), new Term("context window", "上下文窗口"),
        new Term("prompt engineering", "提示词工程"), new Term("tokenizer", "分词器"),
        new Term("retrieval-augmented generation", "检索增强生成"),
        new Term("operating system", "操作系统"), new Term("data structure", "数据结构"),
        new Term("algorithm", "算法"), new Term("binary tree", "二叉树"),
        new Term("linked list", "链表"), new Term("hash table", "哈希表"),
        new Term("source code", "源代码"), new Term("compiler", "编译器"),
        new Term("database", "数据库"), new Term("unit test", "单元测试"),
        new Term("software testing", "软件测试"), new Term("version control", "版本控制"),
        new Term("garbage collection", "垃圾回收"), new Term("memory leak", "内存泄漏"),
        new Term("thread pool", "线程池"), new Term("deadlock", "死锁"),
        new Term("virtual machine", "虚拟机"), new Term("virtual memory", "虚拟内存"),
        new Term("application programming interface", "应用程序编程接口"),
        new Term("access token", "访问令牌"), new Term("refresh token", "刷新令牌"),
        new Term("AI", "人工智能", Sense.Abbreviation), new Term("LLM", "大语言模型", Sense.Abbreviation),
        new Term("NLP", "自然语言处理", Sense.Abbreviation), new Term("API", "应用程序编程接口", Sense.Abbreviation),
        new Term("token", "词元", Sense.ModelToken), new Term("token", "令牌", Sense.SecurityToken),
        new Term("thread", "线程", Sense.Thread), new Term("attention", "注意力", Sense.Attention),
        new Term("inference", "推理", Sense.Inference)
    };

    // Apply cues to the selected text only. Nearby text is never searched for terms.
    static Regex Cues(string latin, string chinese) {
        return new Regex(@"(?<![a-z0-9_])(?:" + latin + @")(?![a-z0-9_])|" + chinese,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
    static readonly Regex Model = Cues(@"llms?|ai|nlp|gpt|qwen|transformers?|neural networks?|language models?|deep learning|machine learning|tokenizers?|embeddings?|context window|model training|model inference|inference (?:server|engine|latency)",
        "人工智能|语言模型|大模型|神经网络|深度学习|机器学习|上下文窗口|分词器|模型推理");
    static readonly Regex Auth = Cues(@"oauth2?|jwt|bearer|authentication|authorization|authenticate|access token|refresh token|api key|api token|credentials?",
        "鉴权|身份验证|身份认证|访问令牌|刷新令牌|授权");
    static readonly Regex Api = Cues("api|https?|login", "接口|登录");
    static readonly Regex Computing = Cues(@"cpu|threads? (?:pool|scheduler)|multithreading|mutex|schedulers?|concurren(?:cy|t)|parallelism|deadlocks?|processes|worker thread|main thread|operating system",
        "并发|多线程|处理器|互斥锁|线程池|操作系统|主线程|进程");
    static readonly Regex OtherThread = Cues("needle|sewing|forum|discussion|replies|conversation|social media", "针线|缝纫|论坛|帖子");
    static readonly Regex OtherAttention = Cues(@"(?:pay|pays|paying|paid)(?: [a-z]+){0,3} attention|attention to|attention span", "集中注意力|引起注意力|吸引注意力");

    // Keep cues local to an occurrence. A paragraph can refer both to LLM tokens
    // and to API credentials. Bound regex work even in a long repeated selection.
    static string Nearby(string text, int start, int end, string context) {
        const string separators = ".!?;。！？；\r\n";
        int left = start, right = end;
        while (left > 0 && start-left < 100 && separators.IndexOf(text[left-1]) < 0) left--;
        while (right < text.Length && right-end < 100 && separators.IndexOf(text[right]) < 0) right++;
        string local = text.Substring(left, right-left);
        if (String.IsNullOrEmpty(context)) return local;
        // A separately requested paragraph may supply clues in the adjacent sentence.
        // Avoid putting the whole source back into the sample for long selections.
        int at = context.IndexOf(text, StringComparison.Ordinal);
        if (at < 0) return local + "\n" + context;
        return (left == 0 ? context.Substring(0, at) : "") + local +
            (right == text.Length ? context.Substring(at + text.Length) : "");
    }

    static bool Fits(Sense sense, bool toChinese, string text, int start, int end, string context) {
        if (sense == Sense.General) return true;
        if (sense == Sense.Abbreviation) return toChinese;
        string sample = Nearby(text, start, end, context);
        switch (sense) {
            case Sense.ModelToken: return !toChinese || (Model.IsMatch(sample) && !Auth.IsMatch(sample));
            case Sense.SecurityToken: return Auth.IsMatch(sample) || (Api.IsMatch(sample) && !Model.IsMatch(sample));
            case Sense.Thread: return !toChinese || (Computing.IsMatch(sample) && !OtherThread.IsMatch(sample));
            case Sense.Attention: return Model.IsMatch(sample) && !OtherAttention.IsMatch(sample);
            case Sense.Inference: return Model.IsMatch(sample) && !sample.Contains("推理小说");
            default: return false;
        }
    }

    static bool Identifier(char c) { return c == '_' || (Char.IsLetterOrDigit(c) && (c < '\u3400' || c > '\u9fff')); }

    // Match literal terms, including C++, .NET and C#. Keep offsets in the original
    // UTF-16 string even when a phrase spans several spaces in an OCR result.
    static int EndOf(string text, int start, string key) {
        if (start > 0 && Identifier(text[start-1]) && (Identifier(key[0]) || key[0]=='.')) return -1;
        int end = start;
        foreach (char c in key) {
            if (end >= text.Length) return -1;
            if (c == ' ') {
                if (!Char.IsWhiteSpace(text[end])) return -1;
                while (end < text.Length && Char.IsWhiteSpace(text[end])) end++;
            } else if (Char.ToUpperInvariant(text[end++]) != Char.ToUpperInvariant(c)) return -1;
        }
        char last = key[key.Length-1];
        if (end < text.Length && (Identifier(last) || last=='+' || last=='#') && Identifier(text[end])) return -1;
        if (end < text.Length && (last=='+' || last=='#') && text[end] == last) return -1;
        if (key.Length == 1 && !Identifier(last) && text.Trim().Length > 1) return -1;
        return end;
    }

    // Group once per direction; the built-in vocabulary cannot change during a session.
    static readonly ILookup<char,Term> English = Index(BuiltIn, true), Chinese = Index(BuiltIn, false);
    static ILookup<char,Term> Index(IEnumerable<Term> terms, bool toChinese) {
        return terms.OrderByDescending(x => x.Key(toChinese).Length)
            .ToLookup(x => Char.ToUpperInvariant(x.Key(toChinese)[0]));
    }

    public static GlossaryMatch[] Match(string source, string target, string context, IEnumerable<GlossaryEntry> personal) {
        if (String.IsNullOrWhiteSpace(source) || (target != "中文" && target != "英文")) return new GlossaryMatch[0];
        bool toChinese = target == "中文";
        var hits = new List<GlossaryMatch>();
        var used = new bool[source.Length];
        var list = personal as ICollection<GlossaryEntry>;
        if (personal != null && (list == null || list.Count > 0)) {
            // Multiple English terms can share one translation. Reserve their span
            // without guessing a reverse translation or falling back to a built-in.
            var terms = personal.GroupBy(x => toChinese ? x.English : x.Chinese, StringComparer.OrdinalIgnoreCase)
                .Select(group => !toChinese && group.Count()>1 ? new Term(null, group.Key)
                    : new Term(group.First().English, group.First().Chinese));
            Scan(source, context, toChinese, Index(terms,toChinese), true, used, hits);
        }
        Scan(source, context, toChinese, toChinese ? English : Chinese, false, used, hits);
        return hits.OrderBy(x => x.Start).ToArray();
    }

    static void Scan(string source, string context, bool toChinese, ILookup<char,Term> byInitial,
        bool personal, bool[] used, List<GlossaryMatch> hits) {
        if (byInitial.Count == 0) return;
        for (int i = 0; i < source.Length; i++) {
            if (used[i]) continue;
            foreach (var term in byInitial[Char.ToUpperInvariant(source[i])]) {
                int end = EndOf(source, i, term.Key(toChinese));
                if (end < 0 || Array.IndexOf(used, true, i, end-i) >= 0) continue;
                if (!Fits(term.Meaning, toChinese, source, i, end, context)) continue;
                for (int j = i; j < end; j++) used[j] = true;
                string translation = term.Key(!toChinese);
                if (translation != null) hits.Add(new GlossaryMatch {
                    Start = i, Length = end-i, Original = source.Substring(i, end-i), Translation = translation, Personal = personal
                });
                break;
            }
        }
    }
}
