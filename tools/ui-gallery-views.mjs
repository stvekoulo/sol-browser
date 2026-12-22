// Données fictives de chaque écran de Sol, dans le format exact envoyé par l'hôte C#.
const icon='data:image/svg+xml;base64,'+Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64"><rect x="4" y="4" width="56" height="56" rx="12" fill="#87a878"/></svg>').toString('base64');
const photo='data:image/svg+xml;base64,'+Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="800"><defs><linearGradient id="g" x2="1" y2="1"><stop stop-color="#e9b384"/><stop offset=".5" stop-color="#7c9d96"/><stop offset="1" stop-color="#1d3b4f"/></linearGradient></defs><rect width="1200" height="800" fill="url(#g)"/></svg>').toString('base64');
const day='2026-12-20T10:00:00Z',shown='20/12/2026 11:00';
const agent={steps:[{id:'1',kind:'read',label:'Lecture de la page',detail:'exemple.fr',status:'done'},{id:'2',kind:'search',label:'Recherche',detail:'horaires',status:'done'}],approval:null};
const approval={...agent,approval:{id:'a',label:'Cliquer sur « Réserver »',detail:'exemple.fr',sensitive:false}};
const ai={connected:true,ready:true,email:'nom@exemple.fr',signingIn:false,error:null,isPrivate:false,tone:0,length:0,categories:true,categorizing:false,categoriesError:null,categoriesUpdated:null,categoriesClassified:12,categoriesPending:3,categoriesBudget:20,models:[{slug:'a',name:'Modèle A'},{slug:'b',name:'Modèle B'}],model:'a',autoApproveActions:false};
const cloud={email:null,busy:false,error:null,notice:null,auto:false,last:null,backups:[]};
const signed={...cloud,email:'nom@exemple.fr',auto:true,last:shown,backups:[{id:'1',device:'PC-BUREAU',bytes:52428800,date:shown}]};
const set=(key,label,hint,on)=>({key,label,hint,on});
const settings=section=>({popup:'settings',section,ai,version:'1.2.30',update:null,check:'idle',zoom:100,uiScale:1,videoQuality:0,downloadSpeedLimit:0,fanEnabled:true,fanTrigger:0,wallpaperCustom:false,
  shortcuts:[{action:'new',title:'Nouvel onglet',keys:'Ctrl+T'},{action:'close',title:'Fermer l’onglet',keys:'Ctrl+W'}],theme:0,language:0,spelling:0,spellingLanguages:['Français','English'],spellingOnline:false,
  cloud:section==='data'?signed:cloud,home:'',wallpaperOn:true,wallpaper:1,wallpaperDaily:false,wallpapers:[1,2,3,4].map(id=>({id,thumb:photo,author:`Auteur ${id}`})),font:0,engine:0,engines:['Google','Bing','DuckDuckGo'],
  sites:[{origin:'https://exemple.fr',host:'exemple.fr',summary:'Micro autorisé'}],permissions:1,siteData:'idle',
  tint:[set('topbar','Barre du haut','',true),set('sidebar','Colonne','',true),set('menus','Menus','',true)],
  items:[set('shield','Bouclier','Bloque les publicités et les traqueurs',true),set('memory','Économie de mémoire','Met en veille les onglets inutilisés',true),set('suggest','Suggestions en ligne','',false),set('pip','Image dans l’image','',true),set('fine','Barre de défilement fine','Apparaît pendant le défilement',false),set('blur','Flou en bas des pages','',true)]});
const items=[{title:'Documentation',url:'https://exemple.fr/doc',kind:'site'},{title:'Un titre de page vraiment très long pour vérifier la coupe du texte dans une ligne',url:'https://exemple.org/un/chemin/long',kind:'site'},{title:'Actualités',url:'https://actu.fr',kind:'history'}];
const note=(id,title,text,more={})=>({id,title,text,url:'',updated:day,created:day,kind:'note',tags:['travail'],pinned:false,archived:false,reviewed:false,deleted:null,due:null,files:[],history:[],comments:[],...more});
const notes=[note('1','Liste de courses','- [ ] Pain\n- [x] Lait',{kind:'task',pinned:true}),note('2','Idée de voyage','Passer par **Lisbonne** au printemps.',{kind:'idea',tags:['voyage','2027']}),note('3','Compte rendu','Réunion du lundi avec l’équipe.')];
const notesData=(draft=note('','','',{tags:[]}))=>({popup:'notes',items:notes,draft,error:null,privateMode:false,aiEnabled:true,attachments:[],archiveDays:30});
const groupColors=['#8fa8e8','#8ccfa6','#e3cf7a','#edb07f','#eba3c2','#b9a2ec','#b3b6bf'];
const download=(id,state,more={})=>({id,name:`fichier-${id}.zip`,received:42e6,total:120e6,state,canResume:state!=='Completed',...more});
const downloads=[download('1','InProgress'),download('2','InProgress',{paused:true}),download('3','Completed',{received:120e6}),download('4','Interrupted',{reason:'network',canRetry:true})];
const extension=(id,name,more={})=>({id,name,version:'2.1.0',enabled:true,page:true,options:true,pinned:false,icon,store:true,source:'Chrome Web Store',update:null,...more});
const video={popup:'videos',id:'t',title:'Une vidéo de démonstration',protectedMedia:false,phase:'ready',sourceId:'s',qualities:[2160,1080,720,480],preferred:1080,selected:1080,audioAvailable:true,items:[{id:'s',label:'Vidéo de la page',kind:'page',host:'exemple.fr'},{id:'f',label:'fichier.mp4',kind:'file',host:'cdn.exemple.fr'}]};
const aiAction=(action,more={})=>({popup:'ai-action',action,text:'Un passage sélectionné sur la page.',source:'exemple.fr',scope:'selection',editable:false,truncated:false,language:'fr',target:'en',ready:true,account:'nom@exemple.fr',busy:false,error:null,result:null,agent:null,request:null,...more});
const chat=more=>({chat:true,ready:true,account:'nom@exemple.fr',busy:false,error:null,messages:[],threadId:'1',threadTitle:null,autoApproveActions:false,attachments:[],...more});
const request=(id,status,type='Fetch')=>({id,method:id==='2'?'POST':'GET',url:`https://api.exemple.fr/v1/articles/${id}`,type,status,mime:'application/json',size:2048,ms:120,failed:null});
const network={panel:'network',tabId:'t',items:[request('1',200),request('2',201),request('3',404),request('4',200,'Document')],console:[{level:'log',text:'Page prête'},{level:'error',text:'Erreur de chargement'}],mock:null,result:null,busy:false};
const site=(title,i)=>({url:`https://${title.toLowerCase()}.fr/${i}`,title,last:Date.parse(day),icon:i%2?undefined:'i'});
const start={event:'start',privateMode:false,wallpaper:false,lang:'fr',icons:{i:icon},favorites:['Actu','Docs','Mail','Musique','Agenda','Cartes'].map(site),history:['Recette','Journal','Forum'].map(site),
  groups:[{id:'1',name:'Travail',color:'#8fa8e8',count:3},{id:'2',name:'Lecture',color:'#e3cf7a',count:5}],categories:[{name:'Lecture',total:4,links:['Un','Deux','Trois'].map(site)}]};
const welcome=first=>({welcome:'state',first,name:'',theme:0,font:0,language:0,engine:0,engines:['Google','Bing','DuckDuckGo'],pip:true,cloud,browsers:[{id:'chrome',name:'Chrome',profiles:[{folder:'Default',name:'Personnel'}]},{id:'edge',name:'Edge',profiles:[{folder:'Default',name:'Profil 1'}]}]});
const tab=(id,title,more={})=>({id,url:`https://exemple.fr/${id}`,title,pinned:false,groupId:null,sessionId:'',sessionName:'',device:null,zoom:100,loading:false,canGoBack:true,canGoForward:false,bookmarked:false,...more});
const shell={tabs:[tab('1','Épinglé',{pinned:true}),tab('2','Documentation'),tab('3','Projet Alpha',{groupId:'g'}),tab('4','Recherche',{groupId:'g'}),tab('5','Musique')],groups:[{id:'g',name:'Travail',color:'#8fa8e8',icon:'',collapsed:false}],
  activeId:'2',privateMode:false,aiAvailable:true,shield:true,extensions:[{id:'e',name:'Bloqueur',icon}],shortcuts:[{url:'https://a.fr',name:'Actu',icon,tabId:null}],split:{primaryId:null,secondaryId:null,ratio:.5,visible:false},profile:'Défaut',maximized:false,downloads:{count:2,active:1,docked:false}};

const clickText=text=>`[...document.querySelectorAll('button,[role=radio],[role=button],summary')].find(b=>b.textContent.trim().includes(${JSON.stringify(text)})||(b.getAttribute('aria-label')??'').includes(${JSON.stringify(text)}))?.click()`;
const popup=(name,width,data,act)=>({name,page:'#popup',width:Math.round(width*.92),fit:'.sol-popup-card',data:[{fresh:true},data],act});
const page=(name,hash,width,height,data,act,more={})=>({name,page:hash,width,height,data,act,...more});
const next=`(document.querySelector('.welcome-intro-go')||document.querySelector('.welcome-next'))?.click()`;

export const views=[
  popup('palette',500,{popup:'palette',listHeight:340,items:[['Nouvel onglet','Ctrl+T'],['Rouvrir l’onglet fermé','Ctrl+Maj+T'],['Historique','Ctrl+H'],['Ouvrir les notes','Ctrl+Maj+M']].map(([title,shortcut],i)=>({id:`${i}`,title,hint:'',shortcut,group:i<3?'Actions':'Notes',keywords:''}))}),
  popup('favoris',360,{popup:'library',tab:'bookmarks',query:'',page:0,pageSize:50,total:120,bookmarks:items,history:items}),
  popup('historique',360,{popup:'library',tab:'history',query:'',page:0,pageSize:50,total:120,bookmarks:items,history:items}),
  popup('historique-vide',360,{popup:'library',tab:'history',query:'zzz',page:0,pageSize:50,total:0,bookmarks:[],history:[]}),
  popup('menu',260,{popup:'menu',items:['Session de cet onglet…','Épingler l’onglet','','Dupliquer l’onglet','Fermer l\'onglet']}),
  popup('suggestions',540,{popup:'suggestions',items:[{url:'q',title:'recette de pain',kind:'search'},...items]}),
  popup('telechargements',360,{popup:'downloads',items:downloads,floating:true}),
  popup('telechargements-vide',360,{popup:'downloads',items:[],floating:false}),
  ...['general','appearance','privacy','data','about'].map(section=>popup(`reglages-${section}`,420,settings(section))),
  popup('profils',300,{popup:'profiles',items:[{id:'a',name:'Défaut',current:true,renamable:false,deletable:false},{id:'b',name:'Travail',current:false,renamable:true,deletable:true}]}),
  popup('sessions',350,{popup:'sessions',id:'1',current:'',site:'exemple.fr',deleting:null,items:[{id:'a',name:'Compte pro',count:0},{id:'b',name:'Essai',count:2}]}),
  popup('sessions-renommer',350,{popup:'sessions',id:'1',current:'',site:'exemple.fr',deleting:null,items:[{id:'a',name:'Compte pro',count:0},{id:'b',name:'Essai',count:2}]},clickText('Renommer')),
  popup('extensions',560,{popup:'extensions',session:'',devMode:true,updates:'',installed:[extension('1','Bloqueur de publicités',{pinned:true}),extension('2','Gestionnaire de mots de passe',{update:'2.2.0'}),extension('3','Traducteur',{enabled:false}),extension('4','Capture'),extension('5','Lecteur'),extension('6','Notes')]}),
  popup('extensions-vide',560,{popup:'extensions',session:'',devMode:false,updates:'',installed:[]}),
  popup('extension-accord',440,{popup:'extension-confirm',id:'1',name:'Bloqueur',version:'2.1.0',icon,update:false,access:['Lire et modifier vos données sur tous les sites','Afficher des notifications']}),
  popup('groupe-creer',340,{popup:'group-edit',create:true,id:'',name:'',color:'#8fa8e8',icon:'',presets:groupColors,count:3,ai:true,suggesting:false,suggestion:{name:'Projet',color:'#e3cf7a',icon:'📖'}}),
  popup('groupe',340,{popup:'group-edit',create:false,id:'1',name:'Travail',color:'#8fa8e8',icon:'📖',presets:groupColors}),
  popup('raccourci',340,{popup:'shortcut-edit',id:'0',name:'Actu',url:'https://actu.fr'}),
  popup('appareils',340,{popup:'compare-pick',id:'1',min:2,max:4,devices:[{name:'iphone',label:'iPhone 16',size:'393 × 852',on:true},{name:'pixel',label:'Pixel 9',size:'412 × 915',on:true},{name:'ipad',label:'iPad',size:'820 × 1180',on:false}]}),
  popup('permission',360,{popup:'permission',site:'exemple.fr',what:'utiliser votre microphone',secure:true}),
  popup('saisie',340,{popup:'prompt',title:'Nouvelle session',hint:'Un nom court, visible dans l’onglet.',placeholder:'Nom',submit:'Créer',value:'',command:'session.new',id:null}),
  popup('saisie-secrete',340,{popup:'prompt',title:'Clé de sauvegarde',hint:'Sol ne peut pas la retrouver pour vous.',placeholder:'Clé',submit:'Valider',value:'',command:'x',id:null,secret:true}),
  popup('avis',340,{popup:'notice',title:'Capture enregistrée',hint:'Dans votre dossier Images.'}),
  popup('site-effacer',390,{popup:'site-reset',site:'exemple.fr',session:'Session actuelle'}),
  popup('partage-ecran',260,{popup:'split-layout',ratio:.5}),
  popup('espaces',420,{popup:'workspaces',error:'',canSave:true,items:[{id:'1',name:'Projet Alpha',count:6,updated:day},{id:'2',name:'Vacances',count:3,updated:day}]}),
  popup('reseau-local',400,{popup:'lan-preview',items:[{name:'Wi-Fi',address:'192.0.2.10',url:'http://192.0.2.10:3000'}]}),
  popup('traduction',340,{popup:'translation',id:'1',target:'fr',available:true,original:false}),
  popup('note-choisir',360,{popup:'notes-select',items:notes.map(({id,title})=>({id,title}))}),
  popup('notes-rapides',480,notesData(note('1','Liste de courses','- [ ] Pain\n- [x] Lait'))),
  popup('video',520,video),
  popup('video-liste',520,{...video,collection:{token:'c',mode:'playlist',start:0,more:true,entries:[1,2,3].map(i=>({key:`${i}`,title:`Épisode ${i}`,position:i,host:'exemple.fr'}))}}),
  popup('ia-resume',490,aiAction('summary',{result:'Le passage présente **trois points** essentiels.',agent})),
  popup('ia-question',490,aiAction('ask')),
  popup('ia-traduire',490,aiAction('translate')),
  page('chat','#chat',380,720,[chat({messages:[{from:'user',text:'Résume cette page.'},{from:'assistant',text:'Voici un **résumé** en deux points :\n\n- Un premier point\n- Un second point'}],agent}),{event:'chat.context',available:true,enabled:true,title:'Documentation'}]),
  page('chat-accord','#chat',380,720,[chat({busy:true,messages:[{from:'user',text:'Réserve une table.'}],agent:approval})]),
  page('chat-vide','#chat',380,720,[chat({})]),
  page('chat-historique','#chat',380,720,[chat({}),{chatHistory:true,items:[{id:'1',title:'Résumé de page',updated:day},{id:'2',title:'Idées de voyage',updated:day}]}],clickText('Historique')),
  page('chat-connexion','#chat',380,720,[chat({ready:false,account:''})]),
  page('reseau','#panel',760,460,[network]),
  page('reseau-composer','#panel',760,560,[network],`document.querySelectorAll('.net-bar [role=radio]')[2]?.click()`),
  page('encart','#dock',300,420,[{items:downloads,update:null,expanded:true}]),
  page('encart-replie','#dock',240,120,[{items:downloads,update:null,expanded:false}]),
  page('encart-version','#dock',300,160,[{items:[],update:{version:'1.2.31',percent:100,ready:true}}]),
  page('capture','#capture',640,300,[{event:'capture-open',mode:'visible',device:false}]),
  page('barres','',1180,760,[{event:'sidebar',open:true,width:296},shell]),
  page('barres-scindees','',1180,760,[{event:'sidebar',open:true,width:220},{...shell,split:{primaryId:'2',secondaryId:'5',ratio:.5,visible:true}}]),
  page('nouvel-onglet','#start',1100,820,[start],null,{host:'start.sol'}),
  page('nouvel-onglet-photo','#start',1100,820,[{...start,wallpaper:true,wallpaperPhoto:true},{event:'start-wallpaper',url:photo,tint:'#7c9d96',author:'Auteur'}],null,{host:'start.sol'}),
  page('notes','#notes',1180,760,[notesData()],null,{host:'start.sol'}),
  page('notes-editeur','#notes',1180,760,[notesData(notes[1])],null,{host:'start.sol'}),
  page('notes-etroit','#notes',560,760,[notesData()],null,{host:'start.sol'}),
  ...[0,1,2,3,4,5,6].map(step=>page(`accueil-${step}`,'#welcome',1000,720,[welcome(true)],step?Array(step).fill(next):null)),
];
