// Sites et notes montrés sur la fiche du Microsoft Store. Aucun compte ni donnée personnelle.
const learn=language=>`https://learn.microsoft.com/${language}/windows/apps/`;
export const captions={
  fr:{home:'Page d’accueil de Sol sous Windows',groups:'Groupes et onglets épinglés dans Sol sous Windows',search:'Recherche et commandes au clavier',bookmarks:'Onglets enregistrés dans les favoris',split:'Deux pages côte à côte dans Sol sous Windows',notes:'Notes intégrées, enregistrées sur votre PC',ai:'Panneau Sol AI'},
  en:{home:'Sol home page on Windows',groups:'Tab groups and pinned tabs in Sol on Windows',search:'Search and commands from the keyboard',bookmarks:'Tabs saved to bookmarks',split:'Two web pages side by side in Sol on Windows',notes:'Built-in notes, saved on your PC',ai:'Sol AI panel'},
};
export const showcases={
  fr:{
    home:[['Accueil','https://start.sol/index.html#start'],['Bénin — Wikipédia','https://fr.wikipedia.org/wiki/B%C3%A9nin'],['Bibliothèque nationale de France','https://www.bnf.fr/fr'],['Cotonou — Wikivoyage','https://fr.wikivoyage.org/wiki/Cotonou'],['OpenStreetMap','https://www.openstreetmap.org/']],
    favorites:[['Wikipédia','https://fr.wikipedia.org/'],['Wikivoyage','https://fr.wikivoyage.org/'],['OpenStreetMap','https://www.openstreetmap.org/'],['MDN Web Docs','https://developer.mozilla.org/fr/']],
    visits:[['Porto-Novo','https://fr.wikipedia.org/wiki/Porto-Novo'],['Ouidah','https://fr.wikivoyage.org/wiki/Ouidah'],['Le Petit Prince','https://fr.wikipedia.org/wiki/Le_Petit_Prince']],
    groups:[['OpenStreetMap','https://www.openstreetmap.org/'],['Projet Gutenberg','https://www.gutenberg.org/'],['Bénin — Wikipédia','https://fr.wikipedia.org/wiki/B%C3%A9nin'],['Bibliothèque nationale de France','https://www.bnf.fr/fr'],['FranceArchives','https://francearchives.gouv.fr/fr/'],['UNESCO','https://www.unesco.org/fr']],
    groupNames:['Culture et patrimoine','À explorer'],
    search:[['Wikivoyage','https://fr.wikivoyage.org/wiki/Cotonou'],['Bénin — Wikipédia','https://fr.wikipedia.org/wiki/B%C3%A9nin'],['OpenStreetMap','https://www.openstreetmap.org/']],
    bookmarks:[['Développement Windows',learn('fr-fr')],['DesignGouv','https://design.numerique.gouv.fr/'],['Data.gouv.fr','https://www.data.gouv.fr/'],['Archives du web','https://archive.org/web/']],
    split:[['Wikivoyage','https://fr.wikivoyage.org/wiki/Wikivoyage:Accueil'],['Microsoft Learn',learn('fr-fr')]],
    notes:[['MDN Web Docs','https://developer.mozilla.org/fr/docs/Web']],
    ai:[['Les Fleurs du mal — Wikisource','https://fr.wikisource.org/wiki/Les_Fleurs_du_mal_(1861)'],['OpenStreetMap','https://www.openstreetmap.org/']],
  },
  en:{
    home:[['Home','https://start.sol/index.html#start'],['Jupiter — Wikipedia','https://en.wikipedia.org/wiki/Jupiter'],['NASA','https://www.nasa.gov/'],['Cotonou — Wikivoyage','https://en.wikivoyage.org/wiki/Cotonou'],['OpenStreetMap','https://www.openstreetmap.org/']],
    favorites:[['Wikipedia','https://en.wikipedia.org/'],['Wikivoyage','https://en.wikivoyage.org/'],['OpenStreetMap','https://www.openstreetmap.org/'],['MDN Web Docs','https://developer.mozilla.org/en-US/']],
    visits:[['Gutenberg','https://www.gutenberg.org/'],['W3C','https://www.w3.org/'],['CSS','https://developer.mozilla.org/en-US/docs/Web/CSS']],
    groups:[['OpenStreetMap','https://www.openstreetmap.org/'],['Project Gutenberg','https://www.gutenberg.org/'],['Jupiter — Wikipedia','https://en.wikipedia.org/wiki/Jupiter'],['NASA','https://www.nasa.gov/'],['NOAA','https://www.noaa.gov/'],['USGS','https://www.usgs.gov/']],
    groupNames:['Space research','Earth science'],
    search:[['Wikivoyage','https://en.wikivoyage.org/wiki/Cotonou'],['Jupiter — Wikipedia','https://en.wikipedia.org/wiki/Jupiter'],['OpenStreetMap','https://www.openstreetmap.org/']],
    bookmarks:[['Windows development',learn('en-us')],['IANA','https://www.iana.org/'],['MDN Web Docs','https://developer.mozilla.org/en-US/'],['Web archive','https://archive.org/web/']],
    split:[['W3C','https://www.w3.org/'],['Microsoft Learn',learn('en-us')]],
    notes:[['MDN Web Docs','https://developer.mozilla.org/en-US/docs/Web']],
    ai:[['Jupiter — Wikipedia','https://en.wikipedia.org/wiki/Jupiter'],['OpenStreetMap','https://www.openstreetmap.org/']],
  },
};
const note=(Id,Title,Text,Tags,day)=>({Id,Title,Text,Tags,Url:'',Kind:'note',Updated:`2026-12-${day}T09:00:00Z`});
export const notes={
  fr:[
    note('voyage','Voyage à Cotonou','## À préparer\n\n- [x] Réserver le train\n- [x] Comparer les hôtels\n- [ ] Imprimer le plan du quartier\n\n## À voir\n\n| Lieu | Durée |\n| --- | --- |\n| Marché Dantokpa | 2 h |\n| Fondation Zinsou | 1 h 30 |\n| Ganvié | une demi-journée |\n\n> Garder une matinée libre pour la plage de Fidjrossè.',['voyage'],'18'),
    note('lecture','Livres à lire','- Les Fleurs du mal\n- Le Petit Prince\n- Vingt mille lieues sous les mers',['lecture'],'15'),
    note('site','Idées pour le site','Page d’accueil plus courte, photos plus grandes, menu en trois entrées.',['travail'],'12'),
  ],
  en:[
    note('voyage','Trip to Cotonou','## To prepare\n\n- [x] Book the train\n- [x] Compare hotels\n- [ ] Print the neighborhood map\n\n## To see\n\n| Place | Time |\n| --- | --- |\n| Dantokpa Market | 2 h |\n| Zinsou Foundation | 1 h 30 |\n| Ganvie | half a day |\n\n> Keep one morning free for Fidjrosse beach.',['travel'],'18'),
    note('lecture','Books to read','- The Time Machine\n- Pride and Prejudice\n- Twenty Thousand Leagues Under the Sea',['reading'],'15'),
    note('site','Ideas for the website','Shorter home page, larger photos, a menu with three entries.',['work'],'12'),
  ],
};
