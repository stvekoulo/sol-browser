import {useEffect,useRef,useState,type MouseEvent} from 'react';
import {send} from './bridge';
import {t} from './i18n';

// Glyphes macOS, dessinés au survol du groupe (viewBox 12×12, trait 1.1 comme les feux de signalisation natifs).
const glyph={
  close:<path d="M3.8 3.8l4.4 4.4M8.2 3.8L3.8 8.2"/>,
  minimize:<path d="M3.2 6h5.6"/>,
  maximize:<><path className="fill" d="M3.4 3.4h4L3.4 7.4z"/><path className="fill" d="M8.6 8.6h-4l4-4z"/></>,
  restore:<><path className="fill" d="M5.6 5.6h-3.4l3.4-3.4z"/><path className="fill" d="M6.4 6.4h3.4l-3.4 3.4z"/></>,
};
const Light=({kind,label,icon,onClick}:{kind:string;label:string;icon:keyof typeof glyph;onClick:()=>void})=>
  <button className={`light ${kind}`} aria-label={label} title={label} onClick={onClick} onDoubleClick={e=>e.stopPropagation()}>
    <svg viewBox="0 0 12 12" aria-hidden="true">{glyph[icon]}</svg>
  </button>;

export function WindowControls({maximized}:{maximized:boolean}){
  const [focused,setFocused]=useState(()=>document.hasFocus());
  useEffect(()=>{
    const on=()=>setFocused(true),off=()=>setFocused(false);
    window.addEventListener('focus',on);window.addEventListener('blur',off);
    return()=>{window.removeEventListener('focus',on);window.removeEventListener('blur',off)};
  },[]);
  return <div className={`lights${focused?'':' inactive'}`} aria-label={t('Fenêtre','Window')}>
    <Light kind="close" label={t('Fermer','Close')} icon="close" onClick={()=>send({type:'window.close'})}/>
    <Light kind="minimize" label={t('Réduire','Minimize')} icon="minimize" onClick={()=>send({type:'window.minimize'})}/>
    <Light kind="maximize" label={maximized?t('Restaurer','Restore'):t('Agrandir','Maximize')} icon={maximized?'restore':'maximize'} onClick={()=>send({type:'window.maximize'})}/>
  </div>;
}

export function useWindowDrag(){
  const armed=useRef<{x:number;y:number}|null>(null);
  useEffect(()=>{
    const disarm=()=>{armed.current=null};
    const move=(e:globalThis.MouseEvent)=>{
      if(!armed.current)return;
      if(!(e.buttons&1))return disarm();
      if(Math.abs(e.screenX-armed.current.x)+Math.abs(e.screenY-armed.current.y)<4)return;
      disarm();send({type:'window.drag'});
    };
    window.addEventListener('mousemove',move);window.addEventListener('mouseup',disarm);
    window.addEventListener('mousedown',disarm,true);window.addEventListener('blur',disarm);window.addEventListener('mouseleave',disarm);
    return()=>{window.removeEventListener('mousemove',move);window.removeEventListener('mouseup',disarm);window.removeEventListener('mousedown',disarm,true);window.removeEventListener('blur',disarm);window.removeEventListener('mouseleave',disarm)};
  },[]);
  return {
    onMouseDown:(e:MouseEvent)=>{if(e.button===0&&e.target===e.currentTarget)armed.current={x:e.screenX,y:e.screenY}},
    onDoubleClick:(e:MouseEvent)=>{if(e.target===e.currentTarget)send({type:'window.maximize'})}
  };
}
