using System;
using System.Collections.Generic;

// Plain-text chat stays usable when the provider ignores the optional cue.
// Only assistant content passes through here, never user text or tool arguments.
internal sealed class ExpressionStream
{
    internal const string Instruction =
        "\n壁纸眼神指令。结合上下文、反话和你的回应态度，在自然对话的第一句前写一个标记，如 [[eye:gentle]]。"+
        "joy 开心，warm 亲昵，gentle 心疼安慰，curious 疑惑，surprise 惊讶，serious 认真，sleepy 困倦，calm 平静。"+
        "仅在语气明显转折时才在新句前再标一次，整轮最多三个。不要解释标记。工具调用、代码、严格格式或要求原文时省略。";

    private const string Prefix="[[eye:";
    private static readonly HashSet<string> Known=new HashSet<string>{
        "joy","warm","gentle","curious","surprise","serious","sleepy","calm"
    };
    private readonly Action<string> emit,signal;
    private string pending="";

    internal ExpressionStream(Action<string> output,Action<string> mark)
    {
        emit=output;signal=mark;
    }

    // Keep only a possible incomplete marker between SSE chunks. Offsets
    // reported by signal are in the same clean UTF-16 stream as TTS.
    internal void Feed(string part)
    {
        string s=pending+part;
        pending="";
        int start=0;
        while(start<s.Length) {
            int i=s.IndexOf('[',start);
            if(i<0){emit(s.Substring(start));return;}
            if(i>start)emit(s.Substring(start,i-start));
            int count=Math.Min(Prefix.Length,s.Length-i);
            if(String.Compare(s,i,Prefix,0,count,StringComparison.OrdinalIgnoreCase)!=0){
                emit("[");start=i+1;continue;
            }
            int j=i+Prefix.Length;
            while(j<s.Length && j<i+30 &&
                (Char.IsLetterOrDigit(s[j]) || s[j]==' ' || s[j]=='\t' || s[j]=='-' || s[j]=='_'))j++;
            if(j>=s.Length || (s[j]==']' && j+1==s.Length)){
                pending=s.Substring(i);return;
            }
            if(s[j]!=']' || s[j+1]!=']'){emit("[");start=i+1;continue;}
            string name=s.Substring(i+Prefix.Length,j-i-Prefix.Length).Trim().ToLowerInvariant();
            if(Known.Contains(name))signal(name);
            start=j+2;
        }
    }

    internal void Finish()
    {
        if(pending.Length>0 && pending.Length<Prefix.Length)emit(pending);
        pending="";
    }
}
