'use strict';
// Exercise the production page with a private, deterministic playback timeline.
// All replies originate here. No live model, installed extension or audio device.
const assert=require('node:assert/strict');
const {chromium}=require('playwright');
const {createHmac,randomBytes}=require('node:crypto');
const {pathToFileURL}=require('node:url');
const {resolve}=require('node:path');
const {setTimeout:wait}=require('node:timers/promises');
(async()=>{
  const browser=await chromium.launch({channel:'chrome',headless:true,args:['--disable-gpu']});
  try{
    const page=await browser.newPage({viewport:{width:1366,height:768}});
    page.setDefaultTimeout(3000);
    const key=randomBytes(16).toString('hex');
    const first='晚上好，主人。', repeated='我在。', tail='这是最后一句。';
    const long='现在，让我们从工作台的左边开始，沿着亮起的指示灯一直看到最右边。'.repeat(3);
    const whole=first+'\r\n  '+repeated+repeated+long+tail;
    const same=whole.indexOf(repeated);
    const expressions=[{at:same,mood:'gentle'},{at:same+repeated.length,mood:'warm'},{at:whole.indexOf(tail),mood:'joy'}];
    let answer='',phase='idle',speech=null,error='',polls=0,turns,webTurn=false,reading='';
    let caller=null;
    const gestures=[];
    const cue=(id,from,text,ratio=0)=>({id,from,to:from+text.length,ratio,ms:Math.round(8000*ratio),duration:8000});
    await page.route('http://127.0.0.1:47383/ct003/input',async route=>{
      const [header,json]=route.request().postData().split('\n');
      const cmd=JSON.parse(json);
      if(caller && ['record','release','stop','send'].includes(cmd.op)){
        gestures.push(cmd.op);
        if(cmd.op==='record'){
          assert.equal(cmd.recipient,caller.id);
          phase='recording';
        }else if(cmd.op==='release')phase='idle';
      }
      if(cmd.op==='send'){
        assert.equal(cmd.expressions,true);
        turns=cmd.turns;answer=whole;phase='synthesis';speech={id:0};
        if(cmd.quiet){speech=null;phase='idle';}
        webTurn=cmd.search;
        reading=cmd.text.startsWith('网页 ')?cmd.text.slice(3):'';
        if(reading){answer='网页结果。';phase='idle';speech=null;}
        if(webTurn){answer='查询完成。';phase='idle';speech=null;}
      }
      if(cmd.op==='stop'||cmd.op==='close'){phase='idle';speech=null;answer='';error='';}
      if(cmd.op==='mute' && cmd.quiet){speech=null;phase='idle';}
      const packet={phase,delta:answer.slice(cmd.offset),done:!!answer,ready:true,tts:true,speech,
        webAvailable:true,reading:!!reading,searchStatus:reading||(webTurn?'searched':''),
        sources:webTurn||['read','partial'].includes(reading)?[{title:'官方文档',url:'https://api-docs.deepseek.com/zh-cn/'},{title:'无效',url:'javascript:void(0)'}]:null,
        spoken:speech?.id?whole.slice(speech.from,speech.to):'',error,generation:'fixture',edit:0};
      if(answer===whole)packet.expressions=expressions;
      if(caller){
        packet.contact=caller;packet.mic=true;
        if(cmd.op==='release')Object.assign(packet,{source:'voice',value:'等确认',edit:1});
      }
      const data=Buffer.from(JSON.stringify(packet));
      const tag=createHmac('sha256',key).update('result.'+header.slice(0,49)+'\n').update(data).digest();
      await route.fulfill({status:200,headers:{'Access-Control-Allow-Origin':'*','Content-Type':'application/octet-stream',
        'Content-Length':String(data.length+tag.length)},body:Buffer.concat([tag,data])});
      ++polls;
    });
    await page.goto(pathToFileURL(resolve(__dirname,'../../visual/index.html')).href+'#desk-fairy');
    await page.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
    await page.evaluate(code=>window.wallpaperPropertyListener.applyUserProperties({ct003input:{value:code}}),key);
    const text=async()=>(await page.locator('#fairy-caption').textContent()).replace(/\s/g,'');
    const eye=()=>page.locator('[data-instrument=fairy]:visible').getAttribute('data-expression');
    const tick=async()=>{
      const before=polls;
      for(let i=0;polls<before+2 && i<100;i++)await wait(22);
      assert.ok(polls>=before+2,'waiting for playback updates');
      await wait(24);
    };
    async function ask(question,waitForAudio=true){
      await page.locator('.workshop-tray:visible').dblclick();
      await page.locator('#fairy-draft').fill(question);
      await page.locator('#fairy-draft').press('Enter');
      await page.locator('#fairy-input').waitFor({state:'hidden'});
      if(waitForAudio)await tick();
    }
    await ask('本机预热');
    speech={id:0,warming:true};
    await page.waitForFunction(()=>document.querySelector('#fairy-caption').textContent.includes('预热中'));
    assert.ok(!(await text()).includes(first));
    await page.locator('#fairy-caption').click();
    await page.waitForFunction(()=>document.querySelector('#fairy-caption').textContent.includes('晚上好'));
    assert.equal(speech,null);
    console.log('PASS preview during local cold start switches only this turn to text');
    await ask('开始');
    assert.ok(speech && speech.id===0,'reading early leaves the next utterance enabled');
    assert.ok(!(await text()).includes('晚上好'),'first sentence must wait for the audio, even after full text arrived');
    console.log('PASS no early subtitle while synthesizing');
    phase='speaking';speech=cue(1,0,first);await tick();
    assert.equal(await text(),first);
    assert.equal(await eye(),'calm','no future expression during the first sentence');
    const base=whole.indexOf(repeated);
    for(let i=0;i<2;i++){
      speech=cue(i+2,base+i*repeated.length,repeated);await tick();
      assert.equal(await text(),repeated);
      assert.equal(await eye(),i?'warm':'gentle','same words can have different expressions');
    }
    const start=whole.indexOf(long);
    speech=cue(4,start,long);await tick();
    const initial=await text();assert.ok(long.startsWith(initial)&&initial.length<long.length);
    await wait(5200);assert.equal(await text(),initial,'clock frozen, no automatic page turn');
    assert.equal(await eye(),'warm');
    speech=cue(4,start,long,.98);await tick();
    const ending=await text();assert.ok(long.endsWith(ending)&&ending!==initial);
    await page.evaluate(()=>location.hash='#room-fairy');await wait(290);
    assert.ok(long.endsWith(await text()),'keep position on view change');
    await page.evaluate(()=>location.hash='#desk-fairy');await wait(290);
    assert.ok(long.endsWith(await text()));
    phase='synthesis';speech=cue(4,start,long,1);await tick();
    assert.equal(await text(),ending,'do not reveal the next line in a silent gap');
    assert.equal(await eye(),'warm');
    phase='speaking';speech=cue(5,whole.indexOf(tail),tail);await tick();
    assert.equal(await text(),tail);
    assert.equal(await eye(),'joy');
    phase='idle';speech=cue(5,whole.indexOf(tail),tail,1);
    await wait(550);assert.equal(await text(),tail,'no jump to a prior sentence at completion');
    console.log('PASS repeated text, stalled audio, long sentence, resizing, gap and final hold');
    await ask('异常');
    assert.equal(turns.at(-1).answer,whole,'full history, independent of the visible cue');
    error='合成失败';phase='idle';speech=null;
    await page.waitForFunction(()=>document.querySelector('#fairy-caption').textContent.includes('晚上好'));
    error='';
    await ask('停下');
    phase='speaking';speech=cue(1,0,first);await tick();
    await page.locator('#fairy-caption').click();
    await page.locator('#fairy-subtitles').waitFor({state:'hidden'});
    await wait(350);
    assert.equal(await text(),'');
    assert.equal(await eye(),'idle');
    await ask('静音');
    await page.locator('.workshop-tray:visible').dblclick();
    await page.locator('#fairy-tools').click();await page.locator('#fairy-volume').click();
    await page.waitForFunction(()=>document.querySelector('#fairy-caption').textContent.includes('晚上好'));
    console.log('PASS full history, fallback to text, stop and mute');
    const tools=page.locator('#fairy-tools'),actions=page.locator('#fairy-actions');
    assert.ok(await actions.isHidden());
    await tools.click();
    await page.locator('#fairy-clear').click();
    assert.ok(await page.locator('#fairy-clear.confirm').isVisible());
    await page.keyboard.press('Escape');
    assert.ok(await actions.isHidden());
    assert.ok(await page.locator('#fairy-input').isVisible());
    await tools.click();
    assert.equal(await page.locator('#fairy-clear.confirm').count(),0);
    await page.locator('#fairy-search:enabled').click();
    assert.ok(await actions.isHidden());
    assert.ok(await tools.locator('.globe').isVisible());
    await page.locator('#fairy-draft').fill('查找文档');
    await page.locator('#fairy-draft').press('Enter');
    await page.locator('#fairy-refs').click();
    assert.equal(webTurn,true);
    assert.equal(await page.locator('#fairy-links a:visible').count(),1);
    assert.equal(await page.locator('#fairy-links a').getAttribute('href'),'https://api-docs.deepseek.com/zh-cn/');
    await page.locator('#fairy-refs').click();
    await page.locator('.workshop-tray:visible').dblclick();
    assert.equal(await page.locator('#fairy-search').getAttribute('aria-pressed'),'false');
    assert.ok(await tools.locator('.plus').isVisible());
    await page.locator('#fairy-draft').fill('普通问题');
    await page.locator('#fairy-draft').press('Enter');
    await page.waitForFunction(()=>document.querySelector('#fairy-caption').textContent.includes('晚上好'));
    assert.equal(webTurn,false);
    assert.ok(await page.locator('#fairy-web').isHidden());
    console.log('PASS one-shot web toggle, source list, URL filtering & return to normal');
    for(const [status,label,disabled] of [['read','已阅读 · 来源 1',false],['partial','部分完成 · 来源 1',false],
      ['failed','读取失败 · 未核实',true],['unused','本次未读取网页',true]]){
      await ask('网页 '+status,false);
      const ref=page.locator('#fairy-refs');
      await ref.waitFor({state:'visible'});
      assert.equal(await ref.textContent(),label);
      assert.equal(await ref.isDisabled(),disabled);
      assert.equal(await page.locator('#fairy-links a').count(),disabled?0:1);
      if(status==='read'){
        await ref.click();
        const source=await page.locator('#fairy-links a').boundingBox();
        assert.ok(source && source.y+source.height<768 && source.x+source.width<1366*.73);
        if(process.env.CT003_UI_PREVIEW)await page.screenshot({path:resolve(process.env.CT003_UI_PREVIEW,'source.png')});
        await ref.click();
      }
    }
    console.log('PASS read, mixed, failed and unused page outcomes and cleanup');
    // No device access. Check the actual pointer capture, cancellation and
    // recipient on the web page with an isolated signed session.
    await page.reload();
    await page.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
    answer='';phase='idle';speech=null;reading='';webTurn=false;
    caller={id:'shunguang',name:'叶瞬光',live:true};
    await page.evaluate(code=>window.wallpaperPropertyListener.applyUserProperties({ct003input:{value:code}}),key);
    await page.locator('.workshop-tray:visible').dblclick();
    const mic=page.locator('#fairy-mic');
    await mic.waitFor({state:'visible'});
    await mic.hover();await page.mouse.down();
    await page.waitForSelector('#fairy-mic.recording');
    await page.mouse.move(20,20);await page.mouse.up();
    await page.waitForSelector('#fairy-mic:not(.recording)');
    assert.equal(await page.locator('#fairy-draft').inputValue(),'');
    await mic.hover();await page.mouse.down();
    await page.waitForSelector('#fairy-mic.recording');await page.mouse.up();
    await page.waitForFunction(()=>document.querySelector('#fairy-draft').value==='等确认');
    await wait(250);assert.deepEqual(gestures,['record','stop','record','release']);
    console.log('PASS live contact microphone press, drag to cancel, release to draft, no automatic send');
  } finally { await browser.close(); }
})().catch(err=>{console.error(err);process.exitCode=1;});
