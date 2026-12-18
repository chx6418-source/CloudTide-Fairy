using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// Separate response headers, first usable event, inactivity and the absolute cap.
// Tests use short intervals against a loopback HTTP server, with the same code path.
internal sealed class ApiLimits
{
    internal readonly int Headers, First, Idle, Total;
    internal ApiLimits(int headers,int first,int idle,int total)
    {
        Headers=headers;First=first;Idle=idle;Total=total;
    }
    internal static readonly ApiLimits Chat=new ApiLimits(45000,90000,45000,360000);
    internal static readonly ApiLimits Search=new ApiLimits(60000,120000,75000,360000);
    internal static readonly ApiLimits Speech=new ApiLimits(120000,120000,30000,180000);
    internal static readonly ApiLimits Asr=new ApiLimits(90000,90000,30000,150000);
}

internal sealed class ApiRequest : IDisposable
{
    private readonly ApiLimits limits;
    private readonly CancellationTokenSource total,stage;
    private readonly string name,scope;
    private string failure="等待服务响应超时，请检查网络和服务地址。";
    internal CancellationToken Token {get{return stage.Token;}}
    internal ApiRequest(string service,Uri url,string key,ApiLimits policy,CancellationToken cancel)
    {
        name=service;limits=policy;
        // Each API and credential has its own cooldown. Only a digest is retained.
        using(var sha=SHA256.Create())scope=Convert.ToBase64String(sha.ComputeHash(
            Encoding.UTF8.GetBytes(url.AbsoluteUri+"\n"+key)));
        total=new CancellationTokenSource(limits.Total);
        stage=CancellationTokenSource.CreateLinkedTokenSource(cancel,total.Token);
        stage.CancelAfter(limits.Headers);
    }
    internal void ReceivedHeaders()
    {
        failure="等待首段内容超时，请稍后重试。";
        stage.CancelAfter(limits.First);
    }
    internal void Progress()
    {
        stage.Token.ThrowIfCancellationRequested();
        failure="数据传输停顿过久，已停止等待。";
        stage.CancelAfter(limits.Idle);
    }
    internal UserError Error(string text){return new UserError(name+" · "+text);}
    internal UserError TimedOut(){return Error(total.IsCancellationRequested?"请求已达总时限，请缩短内容后重试。":failure);}

    // An explicit resend from the user is required even after the cooldown expires.
    private static readonly Stopwatch clock=Stopwatch.StartNew();
    private static readonly Dictionary<string,long> pauses=new Dictionary<string,long>();
    internal void CheckReady()
    {
        Token.ThrowIfCancellationRequested();
        lock(pauses){
            long now=clock.ElapsedMilliseconds,until;
            foreach(var id in new List<string>(pauses.Keys))if(pauses[id]<=now)pauses.Remove(id);
            if(pauses.TryGetValue(scope,out until))
                throw new UserError("服务冷却中，请在 "+((until-now+999)/1000)+" 秒后重试。");
        }
    }
    private int Pause(HttpResponseMessage response,int fallbackSeconds)
    {
        var hint=response.Headers.RetryAfter;
        double seconds=fallbackSeconds;
        if(hint!=null){
            if(hint.Delta.HasValue)seconds=hint.Delta.Value.TotalSeconds;
            else if(hint.Date.HasValue)seconds=(hint.Date.Value-DateTimeOffset.UtcNow).TotalSeconds;
        }
        int wait=(int)Math.Min(3600,Math.Max(1,Math.Ceiling(seconds)));
        lock(pauses){
            long old;
            pauses.TryGetValue(scope,out old);
            pauses[scope]=Math.Max(old,clock.ElapsedMilliseconds+1000L*wait);
        }
        return wait;
    }
    internal void CheckStatus(HttpResponseMessage response)
    {
        if(response.IsSuccessStatusCode)return;
        int code=(int)response.StatusCode;
        string info;
        switch(code){
            case 400:case 422:info="请核对模型名称、参数和输入长度。";break;
            case 401:info="认证失败，请检查 API 密钥。";break;
            case 402:info="服务余额不足，请检查账户额度。";break;
            case 403:info="访问被拒绝，请检查密钥和模型权限。";break;
            case 404:case 405:info="接口或模型未找到，请核对地址和模型名。";break;
            case 408:case 504:info="服务请求超时，请稍后重试。";break;
            case 413:info="内容过长，请缩短文字或录音后重试。";break;
            case 429:info="请求受到限流，请在 "+Pause(response,3)+" 秒后重试。";break;
            case 503:info="服务繁忙，请在 "+Pause(response,3)+" 秒后重试。";break;
            default:info=code>=500?"服务暂时异常，请稍后重试。":
                code>=300 && code<400?"接口发生跳转，请填写最终服务地址。":"请求未成功，请检查服务配置。";break;
        }
        if(name=="Fish 音色" && (code==404 || code==405))
            info="服务未提供音色列表，可手动填写音色 ID。";
        if((name=="Fish 本机" || name=="Fish Audio") && (code==400 || code==422 || code==404))
            info="请核对服务地址、音色 ID 和当前加载的模型。";
        throw new UserError("HTTP "+code+" "+info);
    }
    internal UserError ConnectionError(Exception ex,bool local)
    {
        for(Exception cause=ex;cause!=null;cause=cause.InnerException){
            var issue=cause as WebException;
            if(issue==null)continue;
            switch(issue.Status){
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ProxyNameResolutionFailure:return Error("无法解析服务地址，请检查域名、网络或代理。");
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure:return Error("HTTPS 连接失败，请检查证书和系统时间。");
                case WebExceptionStatus.Timeout:return TimedOut();
            }
        }
        return Error(local?"本机服务连接中断，请检查服务是否启动及端口设置。":"连接失败或中断，请检查服务地址和网络。");
    }
    public void Dispose(){stage.Dispose();total.Dispose();}
}
