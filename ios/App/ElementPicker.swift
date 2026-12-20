import Foundation

/// The element picker's page script for the in-app browser (the same picker as the browser extension's and Android's).
enum ElementPicker {
    /// The script with its texts (a JSON object with msg, hide and cancel).
    static func script(_ stringsJSON: String) -> String { js + stringsJSON + ");" }

    /// Adds the hiding rules for the parts the user hid on this site (once per page).
    static func hideScript(_ selectors: [String]) -> String {
        let list = (try? JSONSerialization.data(withJSONObject: selectors)).flatMap { String(data: $0, encoding: .utf8) } ?? "[]"
        return "(function(s){if(document.getElementById('nexonic-hidden'))return;var st=document.createElement('style');st.id='nexonic-hidden';"
            + "(document.head||document.documentElement).appendChild(st);s.forEach(function(x){try{st.sheet.insertRule(x+'{display:none!important}',st.sheet.cssRules.length)}catch(e){}})})(" + list + ");"
    }

    private static let js = #"""
(function(T){
if(window.__nexonicPicker){return;}
var host=document.createElement('div');host.style.cssText='all:initial;position:fixed;inset:0;z-index:2147483647;pointer-events:none';
var root=host.attachShadow({mode:'closed'});
root.innerHTML='<style>.box{position:fixed;pointer-events:none;background:rgba(220,38,38,.18);outline:2px solid #dc2626;display:none}'+
'.bar{position:fixed;left:8px;right:8px;bottom:12px;pointer-events:auto;display:flex;align-items:center;gap:6px;padding:8px;border-radius:12px;background:#111827;color:#f9fafb;font:14px system-ui,sans-serif}'+
'.msg{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}button{font:inherit;border:0;border-radius:8px;padding:8px 12px;background:#374151;color:#fff}button.go{background:#dc2626}button:disabled{opacity:.45}</style>'+
'<div class="box"></div><div class="bar"><span class="msg"></span><button class="less">\u2212</button><button class="more">+</button><button class="go" disabled></button><button class="stop"></button></div>';
var box=root.querySelector('.box'),msg=root.querySelector('.msg'),go=root.querySelector('.go'),stop=root.querySelector('.stop');
msg.textContent=T.msg;go.textContent=T.hide;stop.textContent=T.cancel;
(document.body||document.documentElement).appendChild(host);
var picked=null,chain=[];
function esc(s){return window.CSS&&CSS.escape?CSS.escape(s):s.replace(/[^a-zA-Z0-9_-]/g,'\\$&');}
function sel(el){var parts=[];for(var e=el;e&&e.nodeType===1&&e!==document.documentElement;e=e.parentElement){
 if(e.id&&/^[a-zA-Z][\w-]{1,60}$/.test(e.id)&&!/\d{4,}/.test(e.id)){parts.unshift('#'+esc(e.id));break;}
 var p=e.tagName.toLowerCase();var cl=[].slice.call(e.classList).filter(function(c){return /^[a-zA-Z][\w-]{1,40}$/.test(c)&&!/\d{4,}/.test(c)}).slice(0,3);
 if(cl.length)p+=cl.map(function(c){return '.'+esc(c)}).join('');
 var sib=e.parentElement?[].slice.call(e.parentElement.children).filter(function(s){return s.tagName===e.tagName}):[];
 if(sib.length>1&&!cl.length)p+=':nth-of-type('+(sib.indexOf(e)+1)+')';
 parts.unshift(p);var s=parts.join(' > ');try{if(document.querySelectorAll(s).length===1)return s;}catch(x){}
 if(parts.length>=6)break;}
 return parts.join(' > ');}
function show(el){if(!el){box.style.display='none';return;}var r=el.getBoundingClientRect();box.style.display='block';box.style.left=r.left+'px';box.style.top=r.top+'px';box.style.width=r.width+'px';box.style.height=r.height+'px';}
function choose(el){picked=el;show(el);msg.textContent=sel(el);go.disabled=false;}
function under(x,y){host.style.display='none';var el=document.elementFromPoint(x,y);host.style.display='';return el&&el!==document.documentElement&&el!==document.body?el:null;}
function onClick(e){if(e.composedPath().indexOf(host)>=0)return;e.preventDefault();e.stopPropagation();e.stopImmediatePropagation();var el=under(e.clientX,e.clientY);if(el){chain=[el];choose(el);}}
root.querySelector('.more').onclick=function(){var p=picked&&picked.parentElement;if(p&&p!==document.body&&p!==document.documentElement){chain.push(p);choose(p);}};
root.querySelector('.less').onclick=function(){if(chain.length>1){chain.pop();choose(chain[chain.length-1]);}};
function end(){document.removeEventListener('click',onClick,true);host.remove();window.__nexonicPicker=undefined;}
go.onclick=function(){if(!picked)return;var s=sel(picked);picked.style.setProperty('display','none','important');window.__nexonicPicked=s;end();};
stop.onclick=end;
document.addEventListener('click',onClick,true);
window.__nexonicPicker=true;
})(
"""#
}
