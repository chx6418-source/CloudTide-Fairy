'use strict';
const path=require('node:path'),fs=require('node:fs'),os=require('node:os');
const {execFileSync}=require('node:child_process');
const dir=fs.mkdtempSync(path.join(os.tmpdir(),'ct003-window-'));
const runner=path.join(dir,'Windows.exe');
const binary=path.resolve(__dirname,'../CloudTide.FairyInput.exe');
const opts={windowsHide:true,stdio:'inherit',timeout:18000};
try{
  execFileSync(path.join(process.env.SystemRoot,'Microsoft.NET/Framework64/v4.0.30319/csc.exe'),
    ['/nologo','/target:exe','/platform:x64','/codepage:65001','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
     '/out:'+runner,path.join(__dirname,'WindowChecks.cs'),path.join(__dirname,'LayoutChecks.cs'),
     path.join(__dirname,'StartupChecks.cs')],opts);
  if(!process.argv.includes('--layout'))execFileSync(runner,[binary,dir,'--startup'],{...opts,timeout:26000});
  if(!process.argv.includes('--startup')){
    execFileSync(runner,[binary,dir,'--layout'],opts);
    if(!process.argv.includes('--layout'))execFileSync(runner,[binary,dir],opts);
  }
}finally{
  fs.rmSync(runner,{force:true});fs.rmdirSync(dir);
}
