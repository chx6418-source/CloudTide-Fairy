'use strict';
// Offline tests. All service endpoints are ephemeral loopback fixtures.
// The synthesis check writes a temporary WAV, never plays it or opens a microphone.
const fs = require('node:fs'), path = require('node:path'), http = require('node:http');
const assert = require('node:assert/strict'), { spawn, execFileSync } = require('node:child_process');
const base = path.resolve(__dirname,'..'), temp = fs.mkdtempSync(path.join(require('node:os').tmpdir(),'ct003-'));
const exe = path.join(temp,'Check.exe');
const contacts=process.argv[2]==='--contacts';
const cosy = process.argv[2]==='--cosyvoice-root'||(contacts&&process.argv[3]) ? path.resolve(process.argv[3]) : null;
const sys = process.env.SystemRoot, speech = path.join(sys,'Microsoft.NET/assembly/GAC_MSIL/System.Speech');
const hits=new Map();
const server = http.createServer(async (req,res)=>{
  try {
    const parts=[];for await(const part of req)parts.push(part);
    const body=Buffer.concat(parts).toString(), auth=req.headers.authorization;
    const json = data=>{res.writeHead(200,{'Content-Type':'application/json'});res.end(JSON.stringify(data));};
    if(req.url==='/v1/references/list'){
      assert.equal(auth,'Bearer local-only');assert.equal(req.method,'GET');
      assert.match(req.headers.accept,/application\/json/);
      return json({success:true,reference_ids:['studio','nicole-local']});
    }
    if(req.url==='/v1/tts'||req.url==='/generate'||(req.url==='/v1/audio/speech' && auth==='Bearer local-only')){
      assert.equal(req.method,'POST');assert.equal(req.headers.model,undefined);
      assert.equal(auth,'Bearer local-only');assert.ok(!/cloud-only|secret|私人/.test(body));
      if(req.url==='/generate'){
        assert.match(req.headers['content-type'],/multipart\/form-data/);
        assert.match(body,/name="voice"\r\n\r\nstudio/);
        assert.match(body,/name="text"\r\n\r\n本机试听/);
      }else if(req.url==='/v1/audio/speech'){
        assert.deepEqual(JSON.parse(body),{model:'s2-pro',input:'本机试听',voice:'studio',response_format:'wav'});
      }else{
        const tts=JSON.parse(body);
        assert.equal(tts.format,'wav');assert.equal(tts.streaming,false);
        assert.equal(tts.reference_id,tts.text==='联系人'?'nicole-local':'studio');
        assert.ok(!('references' in tts || 'input' in tts || 'model' in tts));
        if(tts.text==='取消'){res.writeHead(200,{'content-type':'audio/wav'});res.write('RIFF');return;}
        if(tts.text==='错误')return json({error:'sensitive'});
      }
      res.writeHead(200,{'content-type':'audio/wav'});
      const wav=fs.readFileSync(path.join(temp,'voice.wav'));res.write(wav.subarray(0,21));
      return setTimeout(()=>res.end(wav.subarray(21)),10);
    }
    if(req.url==='/v1/audio/transcriptions'){
      assert.equal(auth,'Bearer input-test');assert.ok(body.includes('RIFF')&&body.includes('speech.wav')&&body.includes('write'));
      if(body.includes('write-fail')){res.writeHead(504);return res.end('sensitive');}
      return json({text:'识别结果'});
    }
    const data=JSON.parse(body);
    if(req.url==='/v1/audio/speech'&&data.input==='故障')return json({error:{message:'sensitive'}});
    if(req.url==='/v1/audio/speech'&&data.input==='限流'){res.writeHead(429,{'Retry-After':'1'});return res.end('sensitive');}
    if(req.url==='/v1/audio/speech'&&data.input==='截断'){
      const clip=fs.readFileSync(path.join(temp,'voice.wav'));
      res.writeHead(200,{'content-type':'audio/wav'});return res.end(clip.subarray(0,clip.length-28));
    }
    if(req.url==='/tts'||req.url==='/v1/audio/speech'){
      if(req.url==='/tts'){
        assert.equal(auth,undefined);assert.ok(['本地','本地。'].includes(data.text) ||
          (data.text.length>0 && '「你直说没关系。」先慢慢说。『还好吗？！』\r\n  “真的……”先慢慢说。'.includes(data.text)));
        assert.equal(data.text_lang,'zh');assert.equal(data.media_type,'wav');
      } else {
        assert.equal(auth,'Bearer voice-test');assert.equal(data.model,'speech');
        assert.equal(data.voice,'a');assert.equal(data.response_format,'wav');
        assert.ok(['第一句。','第二句！'].includes(data.input));
      }
      res.writeHead(200,{'Content-Type':'audio/wav'});res.end(fs.readFileSync(path.join(temp,'voice.wav')));return;
    }
    assert.equal(req.url,'/v1/chat/completions');assert.equal(auth,'Bearer model-test');
    assert.ok(data.stream&&data.model==='dialog'&&data.messages[0].role==='system');
    const input=data.messages.at(-1).content;
    hits.set(input,(hits.get(input)||0)+1);
    const finish=reason=>'data: '+JSON.stringify({choices:[{delta:{content:'半句'},finish_reason:reason}]})+'\n\ndata: [DONE]\n\n';
    if(input==='余额'){res.writeHead(402);return res.end('sensitive');}
    if(input==='超长'){res.writeHead(413);return res.end('sensitive');}
    if(input==='繁忙'){res.writeHead(503,{'Retry-After':'1'});return res.end('sensitive');}
    if(input==='限制' && hits.get(input)===1){res.writeHead(429,{'Retry-After':'2'});return res.end('sensitive');}
    if(input==='限制'||input==='恢复')return json({choices:[{message:{content:'就绪'}}]});
    if(input==='错标JSON'){res.writeHead(200,{'content-type':'text/plain'});return res.end('\ufeff  {"choices":[{"message":{"content":"就绪"}}]}');}
    if(input==='错标SSE'){res.writeHead(200,{'content-type':'application/json'});return res.end(finish('stop').replace('半句','就绪'));}
    if(input==='错误页面'){res.writeHead(200,{'content-type':'text/html'});return res.end('<html>sensitive</html>');}
    if(input==='连不上')return;
    if(input==='下文'){
      assert.deepEqual(data.messages.slice(1,-1),[{role:'user',content:'测试'},{role:'assistant',content:'第一句。第二句！'}]);
      return json({choices:[{message:{content:'收到'}}]});
    }
    if(input==='跳转'){res.writeHead(307,{Location:'/unexpected'});res.end();return;}
    if(input==='限额'){res.writeHead(429);res.end('sensitive');return;}
    if(input==='错误')return json({error:{message:'sensitive'}});
    if(input==='空')return json({choices:[]});
    res.writeHead(200,{'Content-Type':'text/event-stream'});
    const chunk = (delta)=>'data: '+JSON.stringify({choices:[{delta}]})+'\r\n\r\n';
    if(input==='表情回传'){
      assert.ok(data.messages[0].content.includes('[[eye:gentle]]'));
      return res.end(['[','[eye:', 'gentle]', ']第一句。[[eye', ':joy]]第二句！'].map(content=>chunk({content})).join('')+'data: [DONE]\n\n');
    }
    if(input==='仅表情')return res.end(chunk({content:'[[eye:joy]]'})+'data: [DONE]\n\n');
    if(['aborted','insufficient_system_resource','tool_calls'].includes(input))return res.end(finish(input));
    if(input==='报错事件')return res.end(chunk({content:'半句'})+'event: error\ndata: {"message":"sensitive"}\n\ndata: [DONE]\n\n');
    if(input==='分行')return res.end(': ping\r\rdata: {"choices":\rdata: [{"delta":{"content":"就绪"}}]}\r\rdata: [DONE]\r\r');
    if(input==='残缺编码')return res.end(Buffer.concat([Buffer.from('data: {"choices":[{"delta":{"content":"'),Buffer.from([0xff]),Buffer.from('"}}]}\n\ndata: [DONE]\n\n')]));
    if(['空心跳','停顿','慢流','一直输出'].includes(input)){
      let n=0;
      const emit=()=>{n++;res.write(input==='空心跳'||input==='停顿'&&n>1?': keep-alive\n\n':chunk({content:'小'}));};
      emit();
      const timer=setInterval(()=>{
        if(n===8&&input==='慢流')return res.end('data: [DONE]\n\n');
        emit();
      },125);
      res.on('close',()=>clearInterval(timer));return;
    }
    res.write(': ping\n\n'+chunk({role:'assistant'}));
    if(input==='等待')return;
    if(input==='断流'){res.end(chunk({content:'未完成'}));return;}
    const bytes=Buffer.from(chunk({content:'第一句。'})),split=bytes.indexOf('第')+1;
    res.write(bytes.subarray(0,split));
    setTimeout(()=>res.write(bytes.subarray(split)),50);
    setTimeout(()=>res.end(chunk({content:'第二'})+chunk({content:'句！'})+'data: {"choices":[]}\n\ndata: [DONE]\n\n'),600);
  } catch(e) {console.error(e);process.exitCode=1;res.writeHead(500);res.end();}
});
process.on('exit',()=>{
  const profiles=fs.readdirSync(temp).filter(name=>/^(memory-[A-F0-9]{64}|caller-(anby|nicole|ellen|shunguang|sunbringer|robin|severian|custom-[a-f0-9]{32}))\.dat$/.test(name));
  for(const name of ['Check.exe','voice.wav','services.dat','out-0.wav','out-1.wav','out-2.wav','test-speaker0.wav','test-speaker1.wav','quiet.wav',...profiles])fs.rmSync(path.join(temp,name),{force:true});
  fs.rmdirSync(temp);
});
execFileSync(path.join(sys,'Microsoft.NET/Framework64/v4.0.30319/csc.exe'),[
  '/nologo','/target:exe',contacts?'/main:PhoneChecks':'/main:Checks','/platform:x64','/codepage:65001','/out:'+exe,
  '/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
  '/resource:'+path.join(base,'fairy_cosy.py')+',Fairy.Cosy',
  '/resource:'+path.join(base,'fairy_reference.py')+',Fairy.Reference',
  '/r:System.Security.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll',
  '/r:'+path.join(speech,fs.readdirSync(speech).find(d=>d.startsWith('v4.0_')),'System.Speech.dll'),
  // Include the application's assembly attributes, especially its .NET target.
  ...fs.readdirSync(base).filter(name=>name.endsWith('.cs')).map(x=>path.join(base,x)),
  ...(!contacts?[path.join(base,'tests/FishChecks.cs')]:[path.join(base,'tests/DailyChecks.cs')]),path.join(base,contacts?'tests/PhoneChecks.cs':'tests/Checks.cs')
],{stdio:'inherit',windowsHide:true});
if(contacts){
  execFileSync(exe,[temp,...(cosy?[cosy]:[])],{windowsHide:true,stdio:'inherit',timeout:cosy?300000:30000});
}else server.listen(0,'127.0.0.1',()=>{
  const child=spawn(exe,['http://127.0.0.1:'+server.address().port,temp,...(cosy?[cosy]:[])],{windowsHide:true,stdio:'inherit',timeout:cosy?180000:45000});
  child.on('exit',code=>{
    if(code!==0)process.exitCode=1;server.close();server.closeAllConnections();
    if(code===0){
      for(const name of ['aborted','报错事件','连不上','停顿','空心跳','余额','繁忙'])assert.equal(hits.get(name),1,name+' must never replay');
      assert.equal(hits.get('限制'),2,'one request before cooldown and one manual retry afterwards');
      console.log('PASS no automatic replay, including ambiguous failures');
    }
  });
});
