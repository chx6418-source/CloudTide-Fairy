'use strict';
// Stand in for the local extension only. Run the shipped wallpaper code in Chrome.
const {chromium}=require('playwright');
const {resolve}=require('node:path');
const {pathToFileURL}=require('node:url');
const {randomBytes,createHmac}=require('node:crypto');
const assert=require('node:assert/strict');
(async()=>{
  const browser=await chromium.launch({channel:'chrome',headless:true,args:['--disable-gpu']});
  try{
    const page=await browser.newPage({viewport:{width:2160,height:1440}});
    page.setDefaultTimeout(4000);
    const key=randomBytes(16).toString('hex'),events=[];
    let current=false,edit=0,committed=null,rejectedPulse=false,verifiedPulse=false;
    const sample='键盘输入，接着写';
    await page.addInitScript(()=>{ window.wallpaperRegisterAudioListener=()=>{}; });
    await page.route('http://127.0.0.1:47383/ct003/input',async route=>{
      const [header,json]=route.request().postData().split('\n');
      const cmd=JSON.parse(json);
      if(cmd.op==='device'&&cmd.action==='wallReady'){
        assert.equal(cmd.text,'0.6.0');assert.equal(cmd.gain,6);
        assert.ok(!cmd.recipient&&!cmd.turns&&!cmd.calls,'local heartbeat never opens a conversation');
        const valid=createHmac('sha256',key).update(header.slice(0,49)+'\n'+json).digest('hex')===header.slice(50);
        if(!valid){rejectedPulse=true;return route.abort();}
        verifiedPulse=true;
      }else events.push(cmd);
      if(cmd.ack===edit)committed=null;
      if(cmd.op==='edit')current=true;
      if(cmd.op==='commit' && current){committed=sample;edit++;current=false;}
      if(cmd.op==='close')current=false;
      const packet={ready:true,generation:'layout',phase:'idle',editing:current,rows:1,chars:current?sample.length:0,
        edit,source:'ime',enter:false,value:committed,delta:'',webAvailable:true,recent:1,tts:true};
      if(cmd.action==='wallReady')packet.online=true;
      const data=Buffer.from(JSON.stringify(packet));
      const tag=createHmac('sha256',key).update('result.'+header.slice(0,49)+'\n').update(data).digest();
      await route.fulfill({status:200,headers:{'Content-Type':'application/octet-stream',
        'Access-Control-Allow-Origin':'*','Content-Length':String(data.length+tag.length)},body:Buffer.concat([tag,data])});
    });
    await page.goto(pathToFileURL(resolve(__dirname,'../../visual/index.html')).href+'#desk-fairy');
    await page.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
    // WE may first deliver a saved property and only then the runtime pairing.
    const deliver=code=>page.evaluate(value=>window.wallpaperPropertyListener.applyUserProperties({ct003input:{value}}),code);
    await deliver(randomBytes(16).toString('hex'));
    for(let i=0;!rejectedPulse&&i<20;i++)await page.waitForTimeout(50);
    assert.ok(rejectedPulse,'exercise a rejected initial status request');
    await deliver(key);
    for(let i=0;!verifiedPulse&&i<20;i++)await page.waitForTimeout(50);
    assert.ok(verifiedPulse,'runtime pairing must refresh the status before the next timer');
    console.log('PASS runtime property delivery recovers the wall status after a rejected first request');
    const glass=page.locator('.workshop-glass:visible');
    await glass.click();
    await page.waitForTimeout(480);
    assert.deepEqual(events,[],'restored Fairy view, pairing and single click must stay cold');
    const toggle=async screen=>{
      await glass.dblclick();
      await page.waitForFunction(s=>document.documentElement.matches('[data-screen='+s+']:not([data-tuning])'),screen);
      await page.waitForTimeout(120);
    };
    await toggle('original');
    await toggle('fairy');
    assert.deepEqual(events.map(c=>c.op),['sleep','wake'],'one signal per explicit glass toggle, without opening chat');
    assert.equal(events[1].quiet,false);
    assert.ok(await page.locator('#fairy-input').isHidden());
    console.log('PASS restored wallpaper stays cold until an explicit wake, no editor or conversation polling');
    await page.locator('.workshop-tray:visible').dblclick();
    const editing=page.locator('#fairy-input.editing');
    await editing.waitFor();
    const initial=events.find(c=>c.op==='edit');
    await page.evaluate(()=>window.dispatchEvent(new Event('resize')));
    await page.setViewportSize({width:1440,height:900});
    await page.waitForFunction(()=>document.querySelector('#fairy-draft').getBoundingClientRect().width>0);
    await page.waitForTimeout(470);
    assert.equal(events.filter(c=>c.op==='commit').length,0,'a viewport resize must not finish Windows editing');
    assert.equal(events.filter(c=>c.op==='edit').length,1,'resizing must not restart the native textbox or reset the caret');
    const layout=events.filter(c=>c.op==='layout').at(-1);
    assert.ok(layout && layout.left!==initial.left,'visible draft has a new layout');
    const draft=page.locator('#fairy-draft');
    const r=await draft.boundingBox();
    assert.ok(Math.abs(layout.top*900-r.y)<1 && Math.abs(layout.width*1440-r.width)<1);
    assert.ok(await editing.isVisible());
    console.log('PASS real wallpaper keeps one editor across resize and updates its physical bounds');
    // Restore focus with the first click, even if the editor ended between polls.
    current=false;edit++;committed=sample;
    await draft.evaluate(e=>e.click());
    await page.waitForTimeout(470);
    const edits=events.filter(c=>c.op==='edit');
    assert.equal(edits.length,2,'first click after blur must reopen the editor');
    assert.equal(edits[1].text,sample,'resuming must use the latest returned draft');
    assert.equal(await draft.inputValue(),sample);
    assert.ok(await editing.isVisible());
    console.log('PASS early click resumes the native draft without a second click');
    await page.locator('#fairy-tools').click();await page.locator('#fairy-volume').click();
    await page.mouse.click(15,25);
    await page.locator('#fairy-input').waitFor({state:'hidden'});
    assert.equal(events.filter(c=>c.op==='commit').length,1,'intentional dismissal must finish the editor');
    assert.equal(events.filter(c=>c.op==='send').length,0);
    await toggle('original');await toggle('fairy');
    assert.equal(events.filter(c=>c.op==='wake'&&!c.quiet).length,1,'muted wake must not reload the worker');
    assert.equal(events.filter(c=>c.op==='open').length,1,'the glass must not start a conversation');
    console.log('PASS explicit dismissal does not send');
  }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
