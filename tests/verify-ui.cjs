const {chromium}=require('playwright'),path=require('node:path'),assert=require('node:assert/strict'),http=require('node:http'),fs=require('node:fs');
const {pathToFileURL}=require('node:url'),{setTimeout:wait}=require('node:timers/promises');
const at=(...a)=>path.join(__dirname,...a);
const url=pathToFileURL(require('./wallpaper.cjs')('index.html')).href;
const binary=at('../CloudTide.FairyInput.exe');
const tmp=fs.mkdtempSync(path.join(require('node:os').tmpdir(),'ct003-ui-'));
const runner=path.join(tmp,'Integration.exe');
let finish,app,server,browser,feed,port;
const requests=[];
let ttsFailures=0;
const shot=process.env.CT003_UI_PREVIEW;
// Explicit opt-in to one audible local reply. All chat traffic stays on the fixture.
const prewarm=process.argv[2]==='--prewarm-root';
const cosy=prewarm||process.argv[2]==='--cosyvoice-root' ? path.resolve(process.argv[3]) : null;
const autoSearch=process.argv[2]==='--autosearch';
const toolMemory=process.argv[2]==='--memorytools';
const memory=process.argv[2]==='--memory'||toolMemory;
const spokenLines=['你好，主人。','语音和字幕正在同步播放。','测试完成。'];
let voiceTurn=false;
const snap=async(p,name)=>{if(shot)await p.screenshot({path:path.join(shot,name+'.png')});};
async function drive(cmd){
  app.stdin.write(cmd+'\n');let id;
  try {
    const line=await Promise.race([feed.next(),new Promise((_,rej)=>id=setTimeout(()=>rej(Error('timeout '+cmd)),6000))]);
    if(cmd==='setup'){if(!/^[a-f0-9]{32}$/.test(line.value))throw Error(line.value?.startsWith('ERR ')?line.value:'setup failed');return line.value;}
    if(cmd==='voiceState')return line.value;
    assert.equal(line.value,'OK '+cmd);console.log('PASS windows',cmd);
  }finally{clearTimeout(id);}
}
async function main(){
  require('node:child_process').execFileSync(path.join(process.env.SystemRoot,'Microsoft.NET/Framework64/v4.0.30319/csc.exe'),
    ['/nologo','/target:exe','/platform:x64','/codepage:65001','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Net.Http.dll',
    '/out:'+runner,at('Integration.cs')],{windowsHide:true,stdio:'inherit'});
  server=http.createServer(async(req,res)=>{
    const parts=[];for await(const part of req)parts.push(part);
    if(req.url==='/tts-error'){
      ttsFailures++;
      res.writeHead(503);return res.end('sensitive');
    }
    if(req.url!=='/v1/chat/completions')throw Error('unexpected route');
    const {messages:m,tools}=JSON.parse(Buffer.concat(parts));
    requests.push(m);
    if(m.at(-1).content==='fail'){console.log('received retry');res.writeHead(401);return res.end('private text');}
    const chunk=text=>'data: '+JSON.stringify({choices:[{delta:{content:text}}]})+'\n\n';
    if(toolMemory){
      const write=requests.length<=2,id=write?'ct-save':'ct-read',name=write?'write_memory':'read_memory';
      if(m.at(-1).role==='user'){
        assert.deepEqual(tools.map(t=>t.function.name),['read_memory','write_memory']);
        assert.equal(m.length,2);
        if(!write){
          assert.ok(!JSON.stringify(m).includes('初夏松果'),'read must not get its answer up front');
          res.writeHead(200,{'Content-Type':'application/json'});
          return res.end(JSON.stringify({choices:[{message:{tool_calls:[{id,type:'function',function:{name,arguments:'{}'}}]},finish_reason:'tool_calls'}]}));
        }
        res.writeHead(200,{'Content-Type':'text/event-stream'});
        const event=(delta,finish_reason)=>'data: '+JSON.stringify({choices:[{delta,finish_reason}]})+'\n\n';
        res.write(event({tool_calls:[{index:0,id,type:'function',function:{name:'write_',arguments:'{"con'}}]}));
        return res.end(event({tool_calls:[{index:0,function:{name:'memory',arguments:'tent":"我的测试代号是初夏松果"}'}}]})+
          event({},'tool_calls')+'data: [DONE]\n\n');
      }
      assert.equal(tools,undefined);
      assert.deepEqual(m.map(x=>x.role),['system','user','assistant','tool']);
      assert.equal(m[2].tool_calls[0].function.name,name);
      assert.equal(m[2].tool_calls[0].id,id);assert.equal(m[3].tool_call_id,id);
      const result=JSON.parse(m[3].content);
      assert.ok(result.ok);
      if(write)assert.ok(result.added && result.number===1 && result.content==='我的测试代号是初夏松果');
      else assert.deepEqual(result.notes,['我的测试代号是初夏松果']);
      res.writeHead(200,{'Content-Type':'text/event-stream'});
      return res.end(chunk(write?'已经保存代号。':result.notes[0]+'。')+'data: [DONE]\n\n');
    }
    res.writeHead(200,{'Content-Type':'text/event-stream'});
    if(memory){
      const reply=m.at(-1).content==='我习惯喝无糖的茉莉茶。'?'收到。':
        m.at(-1).content==='我习惯喝什么？'&&m[0].content.includes('我习惯喝无糖的茉莉茶。')?'无糖的茉莉茶。':'没有匹配。';
      const usage={prompt_tokens:200,prompt_cache_hit_tokens:150,prompt_cache_miss_tokens:50};
      return res.end(chunk(reply)+'data: '+JSON.stringify({choices:[{delta:{},finish_reason:'stop'}],usage})+'\n\ndata: [DONE]\n\n');
    }
    if(m.at(-1).content==='flood')return res.write(chunk('测').repeat(9000));
    if(m.at(-1).content==='cancel')return res.write(chunk('等待'));
    if(m.at(-1).content==='cut')return res.end(chunk('丢弃这段未完成的文字')+'data: {"choices":[{"delta":{},"finish_reason":"aborted"}]}\n\ndata: [DONE]\n\n');
    if(m.at(-1).content==='lag')return res.write(': keep-alive\n\n');
    if(m.at(-1).content==='quiet-wait'){
      res.write(': waiting\n\n');
      finish=()=>res.end(chunk('…')+'data: [DONE]\n\n');
      return;
    }
    if(m.at(-1).content==='check')return res.end(chunk('连接正常。')+'data: [DONE]\n\n');
    if(m.at(-1).content==='pages')return res.end(chunk('这句话需要分成多段。'.repeat(8)+'最后一段。')+'data: [DONE]\n\n');
    if(m.at(-1).content==='scroll') {
      res.write(chunk('长回复换行和滚动测试。'.repeat(100)));
      finish=()=>res.end(chunk('结尾')+'data: [DONE]\n\n');
      return;
    }
    if(m.at(-1).content.length>4096)return res.end(chunk('长文已收到。')+'data: [DONE]\n\n');
    if(m.at(-1).content==='中文输入测试')return res.end(chunk(voiceTurn?spokenLines.join(''):'输入已收到。')+'data: [DONE]\n\n');
    if(m.at(-1).content==='帮我理一下思路')return res.end(chunk('先告诉我，你最想解决的问题是什么？')+'data: [DONE]\n\n');
    res.write(chunk('晚上好，主人。'));
    finish=()=>res.end(chunk('今天想聊些什么？')+'data: [DONE]\n\n');
  });
  await new Promise(r=>server.listen(0,'127.0.0.1',r));
  browser=await chromium.launch({channel:'chrome',headless:true,args:['--disable-gpu','--force-color-profile=srgb']});
  const p=await browser.newPage({viewport:{width:1440,height:810}});
  // Preserve the wallpaper wire format and Host header on an isolated loopback port.
  await p.route('http://127.0.0.1:47383/ct003/input',route=>new Promise((resolve,reject)=>{
    if(!port)return route.abort().then(resolve,reject);
    const body=route.request().postDataBuffer();
    const request=http.request({host:'127.0.0.1',port,path:'/ct003/input',method:'POST',
      headers:{Host:'127.0.0.1:47383',Origin:'null','Content-Type':'text/plain','Content-Length':body.length,Connection:'close'}},response=>{
      const chunks=[];
      response.on('data',v=>chunks.push(v));
      response.on('end',()=>route.fulfill({status:response.statusCode,headers:{'content-type':'text/plain',
        'access-control-allow-origin':'null'},body:Buffer.concat(chunks)}).then(resolve,reject));
    });
    request.on('error',()=>route.abort().then(resolve,reject));request.end(body);
  }));
  const errs=[];
  p.on('pageerror',e=>errs.push(e.message));
  p.on('request',r=>{if(r.url().startsWith('http'))assert.equal(r.url(),'http://127.0.0.1:47383/ct003/input');});
  p.setDefaultTimeout(4500);
  if(memory)await p.addInitScript(()=>{window.wallpaperRegisterAudioListener=()=>{};});
  await p.goto(url);
  assert.equal(await p.locator('#fairy-draft').getAttribute('maxlength'),'32768','long message entry');
  assert.equal(await p.locator('#fairy-search').count(),1,'web search button');
  await p.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
  const startApp=async(login=false)=>{
    app=require('node:child_process').spawn(runner,[binary,'http://127.0.0.1:'+server.address().port,tmp,...(cosy?[cosy]:autoSearch?['--autosearch']:[]),...(login?['--login']:[])],{cwd:tmp,windowsHide:true,stdio:['pipe','pipe','inherit'],timeout:cosy?195000:60000});
    app.stdin.on('error',()=>{});
    feed=require('node:readline').createInterface({input:app.stdout})[Symbol.asyncIterator]();
    const banner=(await feed.next()).value;
    assert.match(banner,/^PORT \d+$/);port=Number(banner.slice(5));assert.notEqual(port,47383);
  };
  await startApp();
  const code=await drive('setup');
  const pairingFile=path.join(tmp,'pairing.dat');
  assert.equal(fs.existsSync(pairingFile),false,'an unused invitation must not become permanent');
  const pair=key=>p.evaluate(value=>window.wallpaperPropertyListener.applyUserProperties({ct003input:{value}}),key);
  const ui=id=>p.locator('#fairy-'+id);
  const input=ui('input'),caption=ui('caption'),draft=ui('draft'),send=ui('send');
  const wake=async()=>{
    if(await p.locator('html').getAttribute('data-screen')!=='fairy'){
      await p.locator('.workshop-glass:visible').dblclick();
    }
    await p.waitForFunction(()=>document.documentElement.matches('[data-screen=fairy]:not([data-tuning])'));
  };
  const keyboard=async()=>{
    await wake();
    const box=await p.locator('.workshop-tray:visible').boundingBox();
    await p.mouse.dblclick(box.x+box.width*.42,box.y+box.height*.6,{delay:20});
    await input.waitFor({state:'visible'});
  };
  const expectText=async text=>p.waitForFunction(t=>document.querySelector('#fairy-caption').textContent.replace(/\s/g,'').includes(t),text);
  const ask=async text=>{
    if(!await input.isVisible())await keyboard();
    await draft.fill(text);await send.click();await input.waitFor({state:'hidden'});
  };
  const change=async route=>{await p.evaluate(hash=>location.hash=hash,route);await wait(120);};
  async function geometry(){
    const bounds=await p.evaluate(()=>{
      const rect=sel=>document.querySelector(sel).getBoundingClientRect();
      const root='.workshop-'+document.documentElement.dataset.view+' ';
      const scene=rect(root.trim());
      const g=rect(root+'.workshop-glass'),t=rect(root+'.workshop-tray'),s=rect('#fairy-caption'),f=rect('#fairy-input');
      const center=b=>b.x+b.width/2;
      return {
        framing: innerWidth/innerHeight<1.5 || innerWidth/innerHeight>16/9 ||
          (Math.abs(scene.left)<.1 && Math.abs(scene.width-innerWidth)<.1 && Math.abs(scene.height-innerWidth*9/16)<.1),
        anchored:!f.width||(Math.abs(f.y+f.height/2-t.y-.61*t.height)<1&&Math.abs(center(f)-t.x-.415*t.width)<1),
        aligned:!s.width||(Math.abs(center(g)-center(s))<1 && s.top>g.bottom && s.bottom<t.top && s.right<innerWidth && s.left>0),
        noClock:(!f.width||f.top>g.bottom)&&(!s.width||s.top>g.bottom),
        compact:!f.width||(f.height<=51&&f.width<=636&&f.right<innerWidth&&f.left>0)
      };
    });
    assert.deepEqual(bounds,{framing:true,anchored:true,aligned:true,noClock:true,compact:true});
  }
  await pair(code);
  const tray=await p.locator('.workshop-tray:visible').boundingBox();
  const trayClick=(x,y)=>p.mouse.dblclick(tray.x+tray.width*x,tray.y+tray.height*y,{delay:20});
  await trayClick(.42,.6);
  await p.locator('.workshop-glass:visible').dblclick();
  await p.waitForSelector('html[data-tuning]');
  await trayClick(.42,.6);
  await wake();
  await trayClick(.89,.55);
  await trayClick(.4,.21);
  await wait(150);
  assert.ok(!await input.isVisible()&&!fs.existsSync(pairingFile),'Z, transition, mouse and empty tray must not open input');
  await keyboard();
  if(memory)await p.waitForSelector('#fairy-input.editing');
  else await drive('hidden');
  assert.ok(fs.existsSync(pairingFile),'a signed first open persists the pairing');
  const initialLink=fs.readFileSync(pairingFile);
  assert.ok(!initialLink.includes(code),'no unencrypted pairing code');
  if(autoSearch){
    assert.equal(await ui('search').getAttribute('aria-pressed'),'false');
    await draft.fill('绝区零现在池子里有谁？');
    await draft.press('Enter');
    await expectText('正在联网搜索');
    await expectText('公告已核实');
    await ui('refs').click();
    assert.equal(await ui('links').locator('a').getAttribute('href'),'https://example.org/news');
    await snap(p,'auto-search');
    await ui('refs').click();
    await ask('晚上好');await expectText('你好，主人');
    assert.ok(await ui('web').isHidden());
    await keyboard();await ui('search').click();await ask('不要联网，今天的新闻');
    await expectText('本次没有联网');
    assert.ok(await ui('web').isHidden());
    await ask('我想了解《绝区零》近期有哪些新内容。');await expectText('想看角色卡池还是游戏活动');
    await keyboard();assert.equal(await ui('search').getAttribute('aria-pressed'),'false');
    await draft.fill('游戏活动');await draft.press('Enter');
    await expectText('正在联网搜索');await expectText('找到了《绝区零》的活动公告');
    await ui('refs').click();
    assert.equal(await ui('links').locator('a').getAttribute('href'),'https://example.org/events');
    await snap(p,'follow-up');
    await drive('webok');
    console.log('PASS 游戏活动 after a prior game question, two calls mapped to one lookup and a fresh source');
    assert.equal(requests.length,0);
    console.log('PASS automatic lookup via Enter, actual signed channel, pending & sources, normal chat, opt out');
    return;
  }
  async function restart(expected){
    const done=new Promise(resolve=>app.once('exit',resolve));
    port=null;
    app.stdin.end('quit\n');assert.equal(await done,0);
    await startApp(expected==='loginCheck');await drive(expected);
  }
  if(prewarm){
    const state=()=>drive('voiceState');
    const cold=async()=>{await wait(600);assert.equal(await state(),'cold');};
    const running=async(ready=false)=>{
      const until=Date.now()+(ready?120000:4000);
      do{
        const v=await state();
        if(/^ready:/.test(v)||(!ready && /^loading:/.test(v)))return v.split(':')[1];
        await wait(125);
      }while(Date.now()<until);
      assert.fail('expected '+(ready?'ready':'running')+' worker');
    };
    const sleep=async()=>{
      await p.locator('.workshop-glass:visible').dblclick();
      await p.waitForSelector('html[data-screen=original]:not([data-tuning])');
    };
    await draft.press('Escape');await input.waitFor({state:'hidden'});
    await sleep();await drive('enableLocal');await cold();
    await restart('loginCheck');await cold();
    console.log('PASS save and default login do not start Python');
    await wake();assert.ok(await input.isHidden());
    const id=await running();await keyboard();assert.equal(await running(),id);
    assert.equal(await running(true),id);
    assert.equal(requests.length,0);
    console.log('PASS restored pairing wakes before first open and keyboard shares one ready worker');
    await ask('quiet-wait');
    await sleep();assert.equal(await running(),id);
    finish();await cold();await drive('idle');
    console.log('PASS sleep waits for the pending turn then releases the worker');
    await wake();await running();await keyboard();
    await ui('volume').click();await cold();
    await sleep();await wake();await cold();
    await keyboard();await cold();await ui('volume').click();await running();
    await sleep();await cold();
    console.log('PASS muted wake and keyboard stay cold, unmute starts one load and sleep cancels it');
    await drive('loginOnly');await cold();await wake();await cold();
    await keyboard();await cold();
    await draft.press('Escape');await input.waitFor({state:'hidden'});
    await restart('loginCheck');await running();await sleep();await cold();
    assert.ok(fs.readFileSync(pairingFile).equals(initialLink));
    assert.deepEqual(errs,[]);
    console.log('PASS sleep cancels pending load, login-only switches persist and pairing is unchanged');
    return;
  }
  if(memory){
    const enter=async (cmd,expected)=>{
      if(!await input.isVisible())await keyboard();
      await p.waitForSelector('#fairy-input.editing');
      await drive(cmd);await input.waitFor({state:'hidden'});
      await expectText(expected);await caption.waitFor({state:'visible'});
      await drive('idle');
    };
    const closeCaption=async()=>{await caption.click();await caption.waitFor({state:'hidden'});await wait(480);};
    if(toolMemory){
      await enter('saveCode','已经保存代号。');await drive('checkToolNote');
      await closeCaption();await restart('restored');await drive('checkToolNote');
      await enter('findCode','我的测试代号是初夏松果。');await snap(p,'tool-read');
      await enter('readNotes','1．我的测试代号是初夏松果');
      assert.equal(requests.length,4,'one model decision and one receipt for each tool, no request for local list');
      assert.deepEqual(fs.readFileSync(pairingFile),initialLink);assert.deepEqual(errs,[]);
      console.log('PASS memory functions via native keyboard, tool IDs, encrypted restart, model read and local view');
      return;
    }
    await enter('tea','收到。');
    await drive('usage');
    await enter('savePrevious','已写入第1条长期记忆');
    await drive('checkNote');await snap(p,'memory-write');
    await enter('savePrevious','已经记住了');
    await keyboard();await ui('clear').click();await ui('clear').click();await ui('clear').waitFor({state:'hidden'});
    await draft.click();await enter('readNotes','1．我习惯喝无糖的茉莉茶。');
    await closeCaption();await restart('restored');await drive('checkNote');
    await enter('readNotes','1．我习惯喝无糖的茉莉茶。');
    await snap(p,'memory-read');
    assert.equal(requests.length,1,'local memory commands made no chat requests');
    await enter('askTea','无糖的茉莉茶。');
    assert.deepEqual(requests[1].map(m=>m.role),['system','user'],'recall after recent history is cleared');
    await closeCaption();await drive('editNote');await drive('badTts');await restart('restored');
    await enter('readNotes','1．我习惯喝乌龙茶。');
    assert.equal(ttsFailures,0,'memory is not sent to a speech service');
    assert.equal(requests.length,2);
    assert.deepEqual(fs.readFileSync(pairingFile),initialLink,'same permanent pairing after two restarts');
    assert.deepEqual(errs,[]);
    console.log('PASS native Enter, previous user only, duplicate, clear recent, local recall, model context, editor, restart and pairing');
    return;
  }
  if(process.argv[2]==='--pairing'){
    const dismiss=async()=>{await draft.press('Escape');await input.waitFor({state:'hidden'});await wait(450);};
    await dismiss();
    await restart('restored');
    await keyboard();await dismiss();
    assert.deepEqual(fs.readFileSync(pairingFile),initialLink,'stable after extension restart');
    await p.reload();await p.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
    await pair(code);await keyboard();await dismiss();
    assert.deepEqual(fs.readFileSync(pairingFile),initialLink,'stable after wallpaper reload');
    await drive('revoke');await restart('paused');
    const box=await p.locator('.workshop-tray:visible').boundingBox();
    await p.mouse.dblclick(box.x+box.width*.42,box.y+box.height*.6,{delay:20});
    await p.waitForSelector('#input-notice.visible');assert.ok(!await input.isVisible());
    await drive('reset');assert.ok(!fs.existsSync(pairingFile));
    assert.equal(requests.length,0);
    console.log('PASS stable after extension restart & wallpaper reload, revoked after restart, no provider calls');
    return;
  }
  assert.equal(await p.locator('html').getAttribute('data-screen'),'fairy');
  assert.equal(await p.locator('#fairy-dialog,#fairy-log').count(),0);
  assert.equal(await draft.evaluate(el=>el===document.activeElement),true);
  await geometry();
  await draft.pressSequentially('phvm');assert.equal(await draft.inputValue(),'phvm');
  assert.equal(await p.locator('html').getAttribute('data-view'),'desk');
  await change('#desk-fairy');await p.mouse.move(30,25);await draft.fill('Fairy，晚上好。');
  await wait(250);await snap(p,'web-input');
  await draft.press('Enter');
  await expectText('晚上好，主人。');await input.waitFor({state:'hidden'});await geometry();
  await change('#desk-original');
  await p.waitForFunction(()=>!document.documentElement.dataset.tuning);
  assert.equal(await p.locator('html').getAttribute('data-screen'),'original');
  await drive('hidden');
  await p.evaluate(()=>{
    const original=window.fetch;
    window.fetch=async (...args)=>{
      const res=await original(...args);
      if(JSON.parse(args[1].body.split('\n')[1]).op==='poll'){
        window.fetch=original;window.pollLost=true;
        await res.arrayBuffer();
        throw new TypeError('Simulated dropped response');
      }
      return res;
    };
  });
  finish();await p.waitForFunction(()=>window.pollLost);
  await expectText('今天想聊些什么？');
  assert.equal(requests.length,1);
  assert.equal(await caption.textContent(),'晚上好，主人。今天想聊些什么？');
  await p.mouse.dblclick(655,435,{delay:20});
  await p.waitForSelector('html[data-screen="fairy"]');
  await p.waitForSelector('.workshop-desk [data-instrument=fairy]',{state:'visible'});
  await p.mouse.move(32,20);await wait(380);
  await geometry();await snap(p,'web-messages');
  await keyboard();await draft.fill('帮我理一下思路');await wait(240);
  await geometry();
  await send.click();await expectText('你最想解决');
  assert.equal(requests[1].at(-2).role,'assistant');
  assert.equal(requests[1].at(-2).content,'晚上好，主人。今天想聊些什么？');
  await change('#room-fairy');await geometry();await snap(p,'room-reply');
  await keyboard();await wait(250);await geometry();await snap(p,'room-input');
  await ask('scroll');await expectText('滚动测试');
  await ui('next').hover();await ui('next').click();
  assert.equal(await ui('prev').isVisible(),true);
  await ui('prev').click();finish();
  await change('#desk-fairy');await wait(240);await snap(p,'web-long');
  for(const [width,height] of [[2160,1440],[1728,1152],[1920,1200],[1920,1080],[1366,768],[2560,1440],[2560,1080],[1280,1024],[1280,720]]){
    await p.setViewportSize({width,height});
    for(const v of ['room','desk']){await change('#'+v+'-fairy');await geometry();}
  }
  await p.setViewportSize({width:1440,height:810});
  await ask('pages');await expectText('这句话需要');await wait(200);
  let lines='';
  for(let i=0;i<10;i++){
    lines+=(await caption.textContent()).replace(/\s/g,'');
    if(!await ui('next').isVisible())break;
    await ui('next').hover();await ui('next').click();
  }
  assert.equal(lines,'这句话需要分成多段。'.repeat(8)+'最后一段。');
  await ask('cancel');await expectText('等待');await caption.click();
  await caption.waitFor({state:'hidden'});await drive('idle');
  await keyboard();assert.equal(await draft.inputValue(),'cancel');
  await ask('flood');await expectText('测'.repeat(8));
  await caption.click();await caption.waitFor({state:'hidden'});await drive('idle');await drive('hidden');
  await input.waitFor({state:'visible'});
  for(const [width,height] of [[2160,1440],[1728,1152],[1920,1200],[1920,1080],[1366,768],[2560,1440],[2560,1080],[1280,1024],[1280,720]]){
    await p.setViewportSize({width,height});
    for(const v of ['room','desk']){await change('#'+v+'-original');await geometry();}
  }
  await p.setViewportSize({width:1440,height:810});
  assert.equal(await input.isVisible(),false,'switching back to Z closes the editor');
  await ask('fail');await p.waitForFunction(()=>document.querySelector('#input-notice').textContent.includes('密钥'));
  assert.equal(await draft.inputValue(),'fail');
  const seq=requests.length;
  // The service accepted the POST, but its acknowledgement was lost.
  await p.evaluate(()=>{
    const original=window.fetch;
    window.fetch=async(...args)=>{
      const res=await original(...args);
      if(JSON.parse(args[1].body.split('\n')[1]).op==='send'){
        window.fetch=original;
        await res.arrayBuffer();
        throw new TypeError('lost acknowledgement');
      }
      return res;
    };
  });
  await ask('check');await expectText('连接正常。');
  assert.equal(requests.length,seq+1);
  await p.evaluate(()=>{
    const original=window.fetch;
    window.fetch=async(...args)=>{
      if(JSON.parse(args[1].body.split('\n')[1]).op==='send'){
        window.fetch=original;
        throw new TypeError('offline before send');
      }
      return original(...args);
    };
  });
  await ask('not-delivered');
  await input.waitFor({state:'visible'});
  assert.equal(await draft.inputValue(),'not-delivered');
  assert.ok(await caption.isHidden(),'a previous answer cannot confirm a new send');
  assert.equal(requests.length,seq+1);
  await ask('cut');await input.waitFor({state:'visible'});
  assert.equal(await draft.inputValue(),'cut');
  assert.ok((await p.locator('#input-notice').textContent()).includes('中断'));
  await ask('lag');await expectText('等待模型');await caption.click();
  await input.waitFor({state:'visible'});await drive('idle');
  await ask('check');await expectText('连接正常。');
  assert.ok(!JSON.stringify(requests.at(-1)).includes('丢弃这段'));
  assert.equal(requests.length,seq+4);
  console.log('PASS lost send acknowledgement, cancellation, draft restoration and no partial memory');
  await drive('badTts');await ask('check');await expectText('连接正常。');
  await p.waitForFunction(()=>document.querySelector('#input-notice').textContent.includes('朗读'));
  assert.ok(!(await p.locator('#input-notice').textContent()).includes('sensitive'));
  assert.equal(ttsFailures,1);await drive('textMode');
  await ask('check');await expectText('连接正常。');
  assert.equal(requests.at(-1).at(-2).content,'连接正常。');
  assert.equal(requests.length,seq+6);
  console.log('PASS speech API 503 leaves text and memory available without regenerating');
  await keyboard();
  await ui('clear').click();await ui('clear').click();await ui('clear').waitFor({state:'hidden'});
  assert.equal(await draft.inputValue(),'');
  const n=requests.length;
  await ask('记住我喜欢清茶');await expectText('记住了');
  await ask('查看记忆');await expectText('我喜欢清茶');
  assert.equal(requests.length,n,'memory commands must not invoke model');
  await keyboard();
  await draft.fill('请分段整理\n'+'桌面测试。'.repeat(120));
  await p.waitForSelector('#fairy-input.multiline');
  await wait(240);
  const expanded=await ui('input').boundingBox();
  const glass=await p.locator('.workshop-glass:visible').boundingBox();
  assert.ok(expanded.y>glass.y+glass.height && expanded.y+expanded.height<=810,'long text stays below the screen and inside the desktop');
  await snap(p,'long-entry');
  await draft.press('Shift+Enter');
  assert.ok((await draft.inputValue()).includes('\n'));
  await draft.fill('文'.repeat(32766)+'结尾');
  await draft.press('Enter');await expectText('长文已收到。');
  assert.equal(requests.at(-1).at(-1).content.length,32768);
  assert.ok(requests.at(-1)[0].content.includes('我喜欢清茶'));
  await keyboard();await ui('clear').click();await ui('clear').click();
  await ui('clear').waitFor({state:'hidden'});
  await ask('忘记 1');await expectText('已删除第1条');
  await keyboard();
  await draft.fill('草稿');await draft.press('Escape');await input.waitFor({state:'hidden'});
  await wait(420);await keyboard();assert.equal(await draft.inputValue(),'草稿');await drive('hidden');
  await p.mouse.click(18,25);await input.waitFor({state:'hidden'});await wait(430);
  // Simulate the host input restriction and exercise the actual Windows text rectangle.
  await p.addInitScript(()=>{window.wallpaperRegisterAudioListener=()=>{};});
  await p.goto('about:blank');await p.goto(url);await p.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
  await pair(code);await keyboard();await p.waitForSelector('#fairy-input.editing');
  const beforeBlur=requests.length;
  await drive('type');await drive('loseFocus');
  await p.waitForFunction(()=>document.querySelector('#fairy-draft').value==='中文输入测试');
  await drive('afterBlur');
  assert.equal(requests.length,beforeBlur);
  await draft.click();await p.waitForSelector('#fairy-input.editing');
  await drive('type');await send.click();await expectText('输入已收到。');await drive('hidden');
  assert.equal(requests.at(-1).length,2);
  await keyboard();await p.waitForSelector('#fairy-input.editing');await drive('longText');
  await p.waitForSelector('#fairy-input.multiline');
  await wait(450);
  assert.ok((await draft.boundingBox()).height>=120,'long Windows entry needs the complete textarea');
  await drive('sendLong');await expectText('长文已收到。');
  assert.ok(requests.at(-1).at(-1).content.endsWith('结束'));
  assert.ok(requests.at(-1).at(-1).content.length>32760);
  await keyboard();await ui('clear').click();await ui('clear').click();
  await ui('clear').waitFor({state:'hidden'});
  await draft.click();await p.waitForSelector('#fairy-input.editing');
  await drive('type');await send.click();await expectText('输入已收到。');
  await keyboard();await p.waitForSelector('#fairy-input.editing');await drive('enter');
  await input.waitFor({state:'hidden'});await expectText('输入已收到。');
  assert.equal(requests.at(-1).length,4);await drive('hidden');
  await keyboard();await p.waitForSelector('#fairy-input.editing');await drive('escape');
  await input.waitFor({state:'hidden'});await drive('hidden');await wait(470);
  await keyboard();await p.waitForSelector('#fairy-input.editing');
  await drive('modelChange');await ui('clear').waitFor({state:'hidden'});
  await p.waitForFunction(()=>document.querySelector('#fairy-draft').value==='');
  await draft.click();await p.waitForSelector('#fairy-input.editing');await drive('enter');
  await input.waitFor({state:'hidden'});await expectText('输入已收到。');
  assert.equal(requests.at(-1).length,2);
  if(cosy){
    await drive('enableLocal');
    voiceTurn=true;
    await p.evaluate(()=>{
      const original=window.fetch;
      const playback=window.playback={visible:[],cues:[],waiting:false};
      const cap=document.getElementById('fairy-caption');
      new MutationObserver(()=>{
        if(!playback.started)return;
        const value=cap.textContent.replace(/\s/g,'');
        if(value && value!=='…' && value!=='正在合成语音…')
          playback.visible.push({value,time:performance.now(),id:playback.id});
      }).observe(cap,{childList:true,subtree:true,characterData:true});
      window.fetch=async(...args)=>{
        const result=await original(...args);
        const bytes=new Uint8Array(await result.clone().arrayBuffer());
        const payload=JSON.parse(new TextDecoder().decode(bytes.subarray(32)));
        if(JSON.parse(args[1].body.split('\n')[1]).op==='send')playback.started=true;
        if(playback.started){
          const cue=payload.speech;
          playback.id=cue?.id||0;
          if(cue?.id===0)playback.waiting=true;
          if(cue?.id && payload.phase==='speaking')playback.cues.push({...cue,time:performance.now()});
          if(payload.phase==='idle'){playback.done=true;playback.error=!!payload.error;}
        }
        return result;
      };
    });
    await keyboard();await p.waitForSelector('#fairy-input.editing');
    await ui('volume').waitFor({state:'visible'});
    await drive('enter');await input.waitFor({state:'hidden'});
    await p.waitForFunction(()=>window.playback.done,null,{timeout:130000});
    await drive('played');
    const {visible,cues,waiting,error}=await p.evaluate(()=>window.playback);
    assert.ok(waiting&&!error);
    assert.deepEqual(visible.map(x=>x.value),spokenLines);
    assert.deepEqual(visible.map(x=>x.id),[1,2,3]);
    for(const line of visible){
      const samples=cues.filter(x=>x.id===line.id);
      assert.ok(samples.length>2 && samples.every((x,i)=>i===0||x.ms>=samples[i-1].ms));
      const start=samples[0],delay=Math.round(line.time-start.time+start.ms-start.onset);
      console.log('Cue',line.id,'audio duration',start.duration,'ms, first subtitle at approx.',delay,'ms from voice onset');
      assert.ok(delay>=0 && delay<280);
    }
    console.log('PASS no premature captions and one update per real spoken sentence');
  }
  await drive('hidden');await wait(6200);
  assert.equal(await caption.isVisible(),false);assert.equal(await input.isVisible(),false);
  await restart('restored');
  await keyboard();await p.waitForSelector('#fairy-input.editing');
  await drive('escape');await input.waitFor({state:'hidden'});await wait(480);
  assert.deepEqual(fs.readFileSync(pairingFile),initialLink,'reopen must not re-pair or rewrite');
  await p.reload();await p.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
  await pair(code);await keyboard();await p.waitForSelector('#fairy-input.editing');
  await drive('escape');await input.waitFor({state:'hidden'});await wait(480);
  assert.deepEqual(fs.readFileSync(pairingFile),initialLink,'same pairing after wallpaper reload');
  await drive('reset');
  assert.ok(!fs.existsSync(pairingFile),'manual rotation forgets permanent pairing immediately');
  await p.mouse.dblclick(666,665,{delay:20});await p.waitForSelector('#input-notice.visible');
  assert.equal(await input.isVisible(),false);
  assert.deepEqual(errs,[]);
  console.log('PASS keyboard input and monitor subtitles across 9 resolutions x 2 views, both screens, streaming, context, long captions, stop, clear, draft, automatic IME, model change, timeout & revoked pairing');
}
main().catch(e=>{console.error(e);process.exitCode=1}).finally(async()=>{
  if(app && app.exitCode===null){
    const exit=new Promise(r=>app.once('exit',r));
    app.stdin.end('quit\n');
    const stop=setTimeout(()=>{if(app.exitCode===null)app.kill()},2000);
    await exit;clearTimeout(stop);
  }
  if(server){server.close();server.closeAllConnections();}
  if(browser)await browser.close();
  for(const name of fs.readdirSync(tmp))if(/^memory-[A-F0-9]{64}\.dat$/.test(name))fs.rmSync(path.join(tmp,name));
  fs.rmSync(path.join(tmp,'pairing.dat'),{force:true});
  fs.rmSync(path.join(tmp,'services.dat'),{force:true});fs.rmSync(runner,{force:true});fs.rmdirSync(tmp);
});
