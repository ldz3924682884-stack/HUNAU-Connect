(function (account) {
  "use strict";
  const site = "https://sso.hunau.edu.cn";
  function trusted(w) {
    try { return !!w && w.isSecureContext && w.location.origin===site && w.location.protocol==="https:" &&
      !w.location.username && !w.location.password && w.origin===site; } catch (_) { return false; }
  }
  if (window.top!==window || !trusted(window)) return "origin";
  const all=(root,sel)=>Array.from(root.querySelectorAll(sel));
  function visible(el) {
    if (!el || !el.isConnected || !el.getClientRects().length) return false;
    const win=el.ownerDocument.defaultView;
    const rect=el.getBoundingClientRect();
    if(rect.width<=0 || rect.height<=0) return false;
    for(let node=el;node;node=node.parentElement){
      const st=win.getComputedStyle(node);
      if(node.hidden || node.inert || node.getAttribute("aria-hidden")==="true" ||
         st.visibility==="hidden" || st.display==="none" || Number(st.opacity)===0) return false;
    }
    return true;
  }
  const text=e=>(e.innerText||e.value||e.getAttribute("aria-label")||e.title||"").replace(/[\s\u200b-\u200f\ufeff]/g,"");
  const userType=e=>["text","tel","email","number"].includes(e.type);
  const documents=[document];
  // A password panel may be rendered inside an iframe on the same SSO site.
  // Never inspect or message a different origin or an opaque/sandboxed panel.
  for(const frame of all(document,"iframe").filter(visible)){
    try{
      if(!frame.hasAttribute("sandbox") && frame.contentDocument && trusted(frame.contentWindow))
        documents.push(frame.contentDocument);
    }catch(_){}
  }
  const passwords=[];
  for(const doc of documents) {
    for(const e of all(doc,'input[type="password"]').filter(visible)) passwords.push(e);
  }
  if(!passwords.length){
    if(account==="switch"){
      const tabs=all(document,'button[type=button],a,[role=tab],li,span').filter(e=>visible(e)&&
        /^(密码登录|账号密码登录|帐号登录|账号登录|用户名登录)$/.test(text(e)) &&
        !e.closest('button[type=submit],form') && !e.hasAttribute("href"));
      if(tabs.length===1){tabs[0].click();return "tab";}
    }
    return "noPassword";
  }
  if(passwords.length!==1) return "multiple";
  const p=passwords[0],doc=p.ownerDocument,win=doc.defaultView,form=p.form;
  const writable=e=>visible(e)&&!e.readOnly&&!e.matches(":disabled");
  if(!writable(p))return "locked";
  if(/new-password|one-time-code/i.test(p.autocomplete)||
     /重置|确认密码|新密码|修改密码/.test(p.placeholder))return "manual";

  // HUNAU reuses authcode for SMS and password, and even reuses loginways8 IDs.
  // Scope to the form of the sole *visible password input*, never a global ID.
  const box=form||p.closest(".otherways-login")||doc;
  const controls=()=>all(box,"input").filter(e=>visible(e)&&e.form===form);
  const users=controls().filter(e=>userType(e)&&!/captcha|veri(fication)?code|one-time-code|验证码|校验码|动态码|短信码|otp/i.test([e.name,e.id,e.placeholder,e.autocomplete].join(" ")));
  const named=users.filter(e=>/username|user_id|account|学号|工号|邮箱|手机号|账号|用户名|帐号/i.test([e.name,e.id,e.placeholder,e.autocomplete].join(" ")));
  const u=named.length===1?named[0]:users.length===1?users[0]:null;
  if(!u||(!form&&users.length!==1))return "noUser";
  if(p.value)return "occupied";
  if(!writable(u)&&!u.value)return "locked";
  const school=!!form && (form.id==="loginways8"||form.id==="otherways8"||form.matches(".otherways-login.type2")) &&
    p.name==="authcode" && u.name==="username" && (u.classList.contains("email-username")||/邮箱|手机号|学工号/.test(u.placeholder));
  if(doc!==document&&!school)return "manual";
  const challenge=()=>controls().some(e=>/captcha|veri(fication)?code|验证码|动态码|otp|one-time-code|校验码|短信码/i.test([e.name,e.id,e.placeholder,e.autocomplete].join(" ")))||
    all(box,'[class*="captcha" i],[id*="captcha" i],[class*="slider-verify"],.mycode').some(visible);
  function actionOK(button) {
    if(!form)return !button || (!button.form&&!button.hasAttribute("formaction"));
    const href=button&&button.hasAttribute("formaction")?button.formAction:form.action;
    const method=(button&&button.hasAttribute("formmethod")?button.formMethod:form.method).toLowerCase();
    const target=button&&button.hasAttribute("formtarget")?button.formTarget:form.target;
    try{
      const a=new URL(href||win.location.href,doc.baseURI);
      return a.origin===site && !a.username&&!a.password&&method==="post"&&(!target||target.toLowerCase()==="_self");
    }catch(_){return false;}
  }
  function buttonForLogin(){
    const selector='button,input[type=submit],input[type=button],[role=button],a,.login-btn,.loginBtn,.login-button,.exeActionBtn';
    let list=all(box,selector);
    if(form)list=list.concat(all(doc,'button[form],input[form][type=submit]').filter(e=>e.form===form));
    const choices=Array.from(new Set(list)).filter(e=>visible(e)&&!e.matches('[role=tab],button[type=reset]')&&
      (!e.form||e.form===form)&&/^(登录|登陆|登錄|立即登录|统一身份认证登录|登录系统|确定登录|log(in|on)|sign(in|on))$/i.test(text(e)));
    const unique=choices.filter(e=>!choices.some(outer=>outer!==e&&outer.contains(e)));
    if(unique.length!==1)return null;
    const b=unique[0];
    if(b.tagName==="A"&&b.getAttribute("href")&&!/^(#|javascript:void\(0\);?$)/i.test(b.getAttribute("href")))return null;
    if(school&&(!b.matches('button.exeActionBtn,input[type=submit].exeActionBtn')||b.form!==form))return null;
    return b;
  }
  function safe(){
    return trusted(window)&&trusted(win)&&win.document===doc&&p.ownerDocument===doc&&u.ownerDocument===doc&&
      (win===window||(win.frameElement&&visible(win.frameElement)&&!win.frameElement.hasAttribute("sandbox")))&&
      p.type==="password"&&writable(p)&&userType(u)&&visible(u)&&p.form===form&&u.form===form&&actionOK(null);
  }
  if(!safe())return "unsafe";
  const button=buttonForLogin();
  if(button&&!actionOK(button))return "unsafe";
  if(form&&all(doc,'[formaction],[formmethod],[formtarget]').some(e=>e.form===form&&!actionOK(e)))return "unsafe";
  if(challenge()&&!school)return "verify";
  if(!button&&!school)return "noButton";
  if(!Array.isArray(account))return button?"ready":"fillable";
  if(account.length!==2||!account[0]||!account[1]||(u.value&&u.value!==account[0])||p.value)return "occupied";
  function put(el,v){
    const setter=Object.getOwnPropertyDescriptor(win.HTMLInputElement.prototype,"value").set;
    setter.call(el,v);
    el.dispatchEvent(new win.Event("input",{bubbles:true}));
    el.dispatchEvent(new win.Event("change",{bubbles:true}));
  }
  // Keep the login panel in view even on high-DPI displays.
  if(p.getBoundingClientRect().right>win.innerWidth||p.getBoundingClientRect().bottom>win.innerHeight)
    p.scrollIntoView({block:"center",inline:"center",behavior:"instant"});
  if(!u.value&&writable(u))put(u,account[0]);
  if(!safe()||p.value||u.value!==account[0])return "changed";
  put(p,account[1]);
  if(!safe()||p.value!==account[1]||u.value!==account[0])return "changed";
  if(challenge())return "filledVerify";
  const b=buttonForLogin();
  if(!button||b!==button||!writable(b)||b.getAttribute("aria-disabled")==="true"||!actionOK(b))return "filled";
  b.click();
  return "sent";
})
