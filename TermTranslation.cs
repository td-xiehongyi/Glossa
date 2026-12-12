using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// A request owns just the selected/OCR text and its matches. Paragraphs are never
// stored on the card or written to the glossary.
sealed class TermTranslation {
    readonly string source, target;
    readonly GlossaryMatch[] matches;
    public readonly string Warning;

    public TermTranslation(string text,string language,string path,string context) {
        source=text;
        target=language;
        List<GlossaryEntry> personal;
        try { personal=Glossary.Load(path); }
        catch(Exception) {
            Warning="个人术语读取失败，请检查「设置 → 术语库」。";
            personal=new List<GlossaryEntry>();
        }
        matches=Glossary.Match(source,target,context,personal);
    }

    public string Exact {
        get {
            return matches.Length==1 && matches[0].Start==0 && matches[0].Length==source.Length
                ? matches[0].Translation : null;
        }
    }
    public string Label {
        get {
            if(Exact!=null) return matches[0].Personal?"个人术语":"内置术语";
            return "";
        }
    }
    public bool HasDetails { get { return matches.Length>0 && Exact==null; } }
    public string Details {
        get {
            if(Exact!=null) return null;
            return String.Join("\n",matches.Select(m=>m.Original+" → "+m.Translation).Distinct().Take(24));
        }
    }
    public bool HasNewTerms(TermTranslation previous) {
        return previous!=null && matches.Any(m=>!previous.matches.Any(p=>
            m.Start==p.Start && m.Length==p.Length && m.Translation==p.Translation));
    }

    // Argos has no terminology parameter. Use distinct, reversible handles and
    // discard the entire candidate if even one handle changes or disappears.
    static readonly Regex Handle=new Regex(@"ZX[ \t]*([0-9]+)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal string Mask() {
        if(matches.Length==0 || matches.Length>40 || Handle.IsMatch(source)) return null;
        var masked=new StringBuilder();
        int p=0;
        for(int i=0;i<matches.Length;i++) {
            var term=matches[i];
            masked.Append(source,p,term.Start-p);
            masked.Append("ZX").Append(501+i);
            p=term.Start+term.Length;
        }
        return masked.Append(source,p,source.Length-p).ToString();
    }
    internal string Restore(string candidate) {
        var used=new HashSet<int>();
        bool valid=true;
        var restored=Handle.Replace(candidate,m=>{
            int id;
            if(!Int32.TryParse(m.Groups[1].Value,out id) || id<501 || id>=501+matches.Length
                || !used.Add(id) || m.Groups[1].Length!=3) {
                valid=false;
                return "";
            }
            return matches[id-501].Translation;
        });
        return valid && used.Count==matches.Length ? restored : null;
    }
    public async Task<string> Basic(ArgosTranslator engine,CancellationToken token) {
        if(Exact!=null) return Exact;
        var masked=Mask();
        if(masked!=null) {
            var result=Restore(await engine.Translate(masked,target,token));
            if(result!=null) return result;
            token.ThrowIfCancellationRequested();
        }
        return await engine.Translate(source,target,token);
    }
    public Task<string> Enhanced(LocalTranslator engine,string context,Action<string> progress,CancellationToken token) {
        // Send only matching pairs. User-controlled strings stay out of the system prompt.
        if(context==null && matches.Length==0)
            return engine.Translate(source,target,progress,token);
        var terms=matches.OrderByDescending(m=>m.Personal)
            .Select(m=>new {term=m.Original,translation=m.Translation}).Distinct().Take(24).ToArray();
        return engine.TranslateSelection(source,target,terms,context,progress,token);
    }
}
