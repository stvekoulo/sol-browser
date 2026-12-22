// Vérifie les règles de design communes sur chaque écran, en clair et en sombre : un champ a une seule forme et un seul
// contour, aucun contour coloré n'apparaît sans le clavier, et le contenu d'un panneau part de la même marge.
// node tools/check-ui-rules.mjs [filtre] ; l'interface doit être construite (npm run build dans ui).
import {gallery} from './ui-gallery.mjs';

const probe=`(()=>{
  const css=node=>getComputedStyle(node),shown=node=>{const box=node.getBoundingClientRect();return box.width>1&&box.height>1&&node.checkVisibility({opacityProperty:true,visibilityProperty:true});};
  const name=node=>node.tagName.toLowerCase()+(node.id?'#'+node.id:'')+[...node.classList].slice(0,2).map(c=>'.'+c).join('')+(node.getAttribute('aria-label')?'['+node.getAttribute('aria-label').slice(0,24)+']':'');
  const alpha=color=>{const found=/[\\/,]\\s*([\\d.]+%?)\\s*\\)$/.exec(color);return color==='transparent'?0:/^rgba|\\//.test(color)&&found?parseFloat(found[1]):1;};
  const paint=document.createElement('canvas').getContext('2d',{willReadFrequently:true});
  const vivid=color=>{paint.clearRect(0,0,1,1);paint.fillStyle=color;paint.fillRect(0,0,1,1);const [r,g,b]=paint.getImageData(0,0,1,1).data;return Math.max(r,g,b)-Math.min(r,g,b)>70;};
  const outline=node=>{const s=css(node);return s.outlineStyle!=='none'&&parseFloat(s.outlineWidth)>0&&alpha(s.outlineColor)>0;};
  const spread=node=>css(node).boxShadow.split(/,(?![^(]*\\))/).filter(part=>{const lengths=[...part.replace(/[a-z]+\\([^)]*\\)/g,'').matchAll(/(-?[\\d.]+)px/g)].map(m=>+m[1]);return lengths[3]>0&&alpha(/[a-z]+\\([^)]*\\)/.exec(part)?.[0]??'transparent')>0;});
  const zoom=node=>node.currentCSSZoom??1;
  const fields=()=>[...document.querySelectorAll('input:not([type=checkbox],[type=radio],[type=range],[type=file],[type=hidden],[type=color]),textarea,[aria-haspopup=listbox]')].filter(shown)
    .filter(node=>!node.closest('.vditor,.address-pill,[inert]'));
  return {css,shown,name,alpha,vivid,outline,spread,zoom,fields};
})()`;

const rest=`(()=>{const u=${probe},errors=[];
  for(const node of document.querySelectorAll('body *')){if(!u.shown(node))continue;
    if(u.outline(node))errors.push('contour à l’ouverture : '+u.name(node));
    // La couleur sert au remplissage d’un état, jamais à cerner : restent la pastille cochée et le fond d’écran choisi.
    const s=u.css(node);if(!node.matches('[role=checkbox],[role=radio],.wallpaper-tile')&&parseFloat(s.borderTopWidth)&&s.borderTopStyle!=='none'&&u.alpha(s.borderTopColor)>.15&&u.vivid(s.borderTopColor)&&s.borderTopColor!==s.backgroundColor)errors.push('contour coloré : '+u.name(node)+' '+s.borderTopColor);}
  for(const node of document.querySelectorAll('select'))if(u.shown(node))errors.push('liste native : '+u.name(node));
  for(const node of document.querySelectorAll('input[type=checkbox],input[type=radio]'))if(u.shown(node)&&u.css(node).appearance!=='none')errors.push('case native : '+u.name(node));
  const switches=new Set([...document.querySelectorAll('[role=switch]')].filter(u.shown).map(node=>{const box=node.getBoundingClientRect();return Math.round(box.width/u.zoom(node))+'x'+Math.round(box.height/u.zoom(node));}));
  if(switches.size>1)errors.push('interrupteurs de tailles différentes : '+[...switches].join(', '));
  for(const node of [...document.querySelectorAll('[role=checkbox]')].filter(u.shown)){
    const s=u.css(node),z=u.zoom(node),box=node.getBoundingClientRect(),form=[Math.round(box.width/z),Math.round(box.height/z),Math.round(parseFloat(s.borderTopWidth)),parseFloat(s.borderTopLeftRadius)].join('/');
    if(form!=='20/20/1/6')errors.push('case à cocher '+form+' au lieu de 20/20/1/6');
    if(node.ariaChecked==='false'&&u.alpha(s.borderTopColor)<.4)errors.push('case décochée à peine visible : '+s.borderTopColor);
  }
  for(const node of [...document.querySelectorAll('[role=radio][aria-checked=false]')].filter(u.shown))
    if(node.offsetWidth===node.offsetHeight&&node.offsetWidth<=20&&u.alpha(u.css(node).borderTopColor)<.4)errors.push('pastille à peine visible : '+u.css(node).borderTopColor);
  // Rien ne dépasse d’un panneau : ni barre de défilement horizontale, ni verticale quand sa fenêtre est à sa taille.
  const root=document.querySelector('.popup-body #root'),panel=root?.firstElementChild;
  if(root&&root.scrollWidth>root.clientWidth+1)errors.push('panneau trop large de '+(root.scrollWidth-root.clientWidth)+' px');
  if(panel&&panel.getBoundingClientRect().height<=innerHeight+1&&root.scrollHeight>root.clientHeight+1)errors.push('panneau trop haut de '+(root.scrollHeight-root.clientHeight)+' px');
  const quick=[...document.querySelectorAll('.sidebar-quick-btn')].filter(u.shown).map(node=>node.getBoundingClientRect());
  if(new Set(quick.map(box=>Math.round(box.top))).size>1)errors.push('actions rapides sur plusieurs lignes');
  if(quick.some(box=>box.right>document.querySelector('.sidebar-quick-actions').getBoundingClientRect().right))errors.push('actions rapides hors de leur barre');
  // Deux boutons pleins voisins respirent : au moins 4 px, sauf dans une barre à segments.
  const plain=node=>{const s=u.css(node);return u.alpha(s.backgroundColor)>.05||s.backgroundImage!=='none';};
  for(const node of [...document.querySelectorAll('button,[role=button]')].filter(u.shown)){
    const next=node.nextElementSibling;if(!next?.matches('button,[role=button]')||!u.shown(next)||!plain(node)||!plain(next)||node.closest('[role=tablist],[role=radiogroup],[role=toolbar]'))continue;
    const a=node.getBoundingClientRect(),b=next.getBoundingClientRect(),row=Math.abs(a.top-b.top)<4,gap=Math.round((row?b.left-a.right:b.top-a.bottom)/u.zoom(node));
    if(gap<4&&gap>-4)errors.push('boutons collés ('+gap+' px) : '+(node.ariaLabel||node.textContent).trim().slice(0,24)+' | '+(next.ariaLabel||next.textContent).trim().slice(0,24));
  }
  for(const node of u.fields()){
    if(node.closest('[data-bare-field]'))continue;
    const frame=node.closest('.sol-field')??node,s=u.css(frame),label=u.name(node),z=u.zoom(frame),box=frame.getBoundingClientRect();
    const height=Math.round(box.height/z),size=parseFloat(u.css(node).fontSize),long=node.tagName==='TEXTAREA';
    if(!long&&height!==36)errors.push(label+' : hauteur '+height+' au lieu de 36');
    if(long?parseFloat(s.borderTopLeftRadius)!==16:parseFloat(s.borderTopLeftRadius)<18)errors.push(label+' : arrondi '+s.borderTopLeftRadius);
    if(Math.round(size)!==13)errors.push(label+' : texte de '+size+' px');
    if(s.borderTopStyle!=='solid'||s.boxShadow!=='none')errors.push(label+' : contour '+s.borderTopWidth+' '+s.borderTopStyle+', ombre '+s.boxShadow.slice(0,40));
    if(frame!==node&&(parseFloat(u.css(node).borderTopWidth)||u.css(node).boxShadow!=='none'))errors.push(label+' : second contour dans le champ');
  }
  return errors;})()`;

const focused=`(async()=>{const u=${probe},errors=[];
  for(const node of u.fields()){if(node.disabled)continue;node.focus({preventScroll:true});await new Promise(done=>setTimeout(done,220));
    for(let part=node;part&&part!==document.body;part=part.parentElement){const s=u.css(part);
      if(u.outline(part))errors.push(u.name(node)+' : contour ajouté au clic sur '+u.name(part));
      if(part.matches('.sol-field,input,textarea,[aria-haspopup=listbox]')){
        if(parseFloat(s.borderTopWidth)&&u.vivid(s.borderTopColor))errors.push(u.name(node)+' : bordure colorée au clic');
        if(u.spread(part).length)errors.push(u.name(node)+' : halo au clic');}}
  }
  document.activeElement?.blur();return errors;})()`;

// Les fiches : chaque ligne commence à 16 px du bord, sauf ce qui est centré, dans une carte ou dans une sous-liste.
const sheets=/^(reglages-|espaces|reseau-local|traduction|site-effacer|extension-accord|permission|saisie|avis|raccourci|groupe|extensions|sessions|video|ia-|notes-rapides|appareils)/;
const margins=`(()=>{const u=${probe},card=document.querySelector('.sol-popup-card').getBoundingClientRect(),lines=[];
  const inside='.setting-sub,li,[data-inset],[role=listbox],.sol-extension-card,.icons,.shortcuts-list,.wallpaper-grid,.name-form-actions,[role=radiogroup],.video-collection-entry';
  for(const node of document.querySelectorAll('.sol-popup-card *')){if(!u.shown(node)||node.closest(inside)&&!node.matches(inside)||node.closest('[role=slider],.group-color [class*=absolute]'))continue;
    if(node.tagName==='svg'){const up=node.parentElement,tile=[up,up.parentElement,up.parentElement?.parentElement].find(part=>part&&part.getBoundingClientRect().width<60&&u.alpha(u.css(part).backgroundColor)),box=(tile??node).getBoundingClientRect();if(Math.abs(box.left-card.left-card.right+box.right)<4)continue;if(!node.closest('button,.sol-field,.sol-glass-tabs,.popup-segment,.ai-context'))lines.push({node,left:box.left-card.left,top:box.top,bottom:box.bottom,right:card.right-box.right});continue;}if(node.closest('svg'))continue;
    const own=[...node.childNodes].some(c=>c.nodeType===3&&c.data.trim()),solid=node.matches('button:not([role=slider]),input,textarea,img,[role=switch],.sol-field,.sol-glass-tabs,.popup-segment');
    if(!own&&!solid)continue;let box=node.getBoundingClientRect();
    // Une ligne sans fond ni bordure se juge sur son contenu, pas sur la zone de clic qui déborde.
    const plain=node.matches('.extensions-popup > .row,.name-form .profile-row > .row,button.video-back')&&!u.alpha(u.css(node).backgroundColor)&&u.css(node).backgroundImage==='none';
    if(own&&!solid||plain){const range=document.createRange();range.selectNodeContents(node);box=range.getBoundingClientRect();}
    const holder=node.closest('button,.sol-field,.sol-glass-tabs,.popup-segment,.group-preview,.ai-context');if(holder&&holder!==node)continue;
    if(u.css(node).textAlign==='center'&&!solid)continue;
    if(node.matches('li'))box=node.parentElement.getBoundingClientRect(); // la puce, pas le texte
    lines.push({node,left:box.left-card.left,top:box.top,bottom:box.bottom,right:card.right-box.right});}
  const z=u.zoom(document.querySelector('.sol-popup-card')),errors=[];
  for(const line of lines){if(lines.some(o=>o!==line&&o.left<line.left-1&&Math.min(o.bottom,line.bottom)-Math.max(o.top,line.top)>3))continue;
    const left=Math.round(line.left/z);if(Math.abs(left-17)>1&&!(line.right/z<20&&line.left/z>60))errors.push('marge '+left+' : '+u.name(line.node)+' « '+(line.node.textContent||'').trim().slice(0,26)+' »');}
  return errors;})()`;

const filter=process.argv[2]??'';
const failures=[];
const add=(view,theme,list)=>{for(const text of new Set(list))failures.push(`${view.name} (${theme}) : ${text}`);};
await gallery(async(view,theme,screen)=>{
  add(view,theme,await screen.evaluate(rest));
  if(theme==='clair'&&sheets.test(view.name))add(view,theme,await screen.evaluate(margins));
  add(view,theme,await screen.evaluate(focused));
  // Au clavier, le repère doit au contraire se voir.
  if(theme==='clair'&&await screen.evaluate(`!!document.querySelector('button:not(:disabled)')`)){
    await screen.evaluate('document.activeElement?.blur()');
    for(const type of ['keyDown','keyUp'])await screen.call('Input.dispatchKeyEvent',{type,key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
    const seen=await screen.evaluate(`(()=>{const u=${probe},node=document.activeElement;if(!node||node===document.body||node.matches('input,textarea'))return true;
      return [node,node.parentElement,node.parentElement?.parentElement].some(part=>part&&(u.outline(part)||u.spread(part).length>0));})()`);
    if(!seen)add(view,theme,['aucun repère au clavier']);
  }
},{filter,parallel:14});
if(failures.length){console.error(failures.sort().join('\n'));console.error(`${failures.length} écart(s)`);process.exit(1);}
console.log('Champs, contours et marges : conformes sur tous les écrans.');
