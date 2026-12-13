using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

// Reassemble indexed OpenAI tool calls. Parsing the stream never executes a tool.
internal sealed class FunctionCalls
{
    private readonly WebSearch web;
    private readonly MemoryTools memory;
    private readonly Dictionary<int,Fragment> calls=new Dictionary<int,Fragment>();
    internal bool Pending {get{return calls.Count>0;}}
    internal bool Offered {get{return memory!=null || (web!=null && web.Offer);}}
    internal FunctionCalls(WebSearch web,MemoryTools memory){this.web=web;this.memory=memory;}

    private static object Get(object value,string key)
    {
        var map=value as Dictionary<string,object>;object result;
        return map!=null && map.TryGetValue(key,out result)?result:null;
    }
    private static UserError Invalid()
    {
        return new UserError("工具调用不完整或存在冲突，本次没有执行操作。");
    }
    private sealed class Fragment
    {
        internal string Id="",Name="";
        internal readonly StringBuilder Arguments=new StringBuilder();
        internal bool Discard;
        internal void Append(object call)
        {
            var id=Get(call,"id") as string;
            if(!String.IsNullOrEmpty(id)){
                if(id.Length>256 || id.Any(Char.IsControl) || (Id!="" && Id!=id))throw Invalid();
                Id=id;
            }
            var fn=Get(call,"function");
            string name=Get(fn,"name") as string;
            if(!String.IsNullOrEmpty(name) && name!=Name){
                Name=name.StartsWith(Name,StringComparison.Ordinal)?name:Name+name;
                if(Name.Length>64)throw Invalid();
            }
            var part=Get(fn,"arguments");
            if(part==null || Discard)return;
            var data=part as string;
            if(data==null || data.Length>8192-Arguments.Length){Discard=true;Arguments.Clear();return;}
            Arguments.Append(data);
        }
        // A bad search hint falls back to the user's own public query. A bad
        // memory call must never receive that fallback.
        internal string SearchHint()
        {
            if(Discard || Arguments.Length==0 || Arguments.Length>2048)return null;
            try{
                var obj=new JavaScriptSerializer{RecursionLimit=4}.DeserializeObject(Arguments.ToString()) as Dictionary<string,object>;
                if(obj==null || obj.Count!=1)return null;
                var q=Get(obj,"query") as string;
                if(String.IsNullOrWhiteSpace(q) || q.Length>128)return null;
                return q.Trim();
            }catch(ArgumentException){return null;}
             catch(InvalidOperationException){return null;}
        }
    }
    internal bool Collect(object part)
    {
        var items=Get(part,"tool_calls") as object[];
        if(items==null || items.Length==0)return false;
        if(!Offered || items.Length>32)throw Invalid();
        for(int i=0;i<items.Length;i++){
            object call=items[i],index=Get(call,"index"),type=Get(call,"type");
            int at=i;
            if(index!=null && !Int32.TryParse(index.ToString(),out at))throw Invalid();
            if(at<0 || (type!=null && !Object.Equals(type,"function")))throw Invalid();
            Fragment fragment;
            if(!calls.TryGetValue(at,out fragment)){
                if(calls.Count>=32)throw Invalid();
                calls.Add(at,fragment=new Fragment());
            }
            fragment.Append(call);
        }
        return true;
    }
    internal void Confirm()
    {
        if(!Pending)throw Invalid();
        var first=calls.Values.First();
        if(web!=null && web.Offer && calls.Values.All(f=>f.Name==WebSearch.ToolName)){
            web.ConfirmTool(calls.Count==1?first.SearchHint():null);
            return;
        }
        // No parallel edits, mixed web and memory calls or unnamed responses.
        if(memory==null || calls.Count!=1 || first.Discard || String.IsNullOrWhiteSpace(first.Id))throw Invalid();
        memory.Accept(first.Id,first.Name,first.Arguments.ToString());
    }
}
