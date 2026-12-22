# Logiciels tiers livrés avec le navigateur

Le code propre à Sol est placé sous licence [MIT](LICENSE). Les composants tiers distribués avec l'application conservent leurs licences respectives résumées ci-dessous.

## Interface, rendu Markdown, formules et composants visuels

- **Dépendances npm de l'interface** : React, React Markdown, `remark-gfm`, `remark-math`, `rehype-raw`, `rehype-sanitize`, `rehype-highlight`, `rehype-katex`, `highlight.js`, `KaTeX`, `motion`, `qrcode.react`, `clsx`, `tailwind-merge` et les polices `@fontsource-variable/*` fournissent l'interface, le rendu CommonMark/GFM, l'assainissement HTML, la coloration syntaxique et les formules mathématiques. Les textes complets de leurs licences sont collectés automatiquement à chaque compilation et livrés dans `ui/licenses/third-party.txt`.
- **Composants et icônes intégrés** : composants d'agent **beUI** (licence MIT, <https://beui.dev>), blocs **Bencho** (licence MIT), effet de verre **Liquid Glass** (licence MIT, <https://github.com/bilalgursen/liquid-glass>) et icônes **Lucide** (`lucide-react` sous licence ISC, `lucide-animated` sous licence MIT). Leurs notices figurent également dans `ui/licenses/third-party.txt`.

Sources principales : <https://github.com/remarkjs/react-markdown>, <https://github.com/remarkjs/remark-gfm>, <https://github.com/remarkjs/remark-math>, <https://github.com/rehypejs/rehype-sanitize>, <https://github.com/rehypejs/rehype-highlight>, <https://github.com/KaTeX/KaTeX>, <https://github.com/lucide-icons/lucide>.

## Éditeur de notes — Vditor

- `Vditor` 3.11.2, licence MIT, <https://github.com/Vanessa219/vditor>.
- Embarqué hors ligne pour l'édition riche des notes ; le texte complet de sa licence est livré dans `ui/vditor/LICENSE`.

## Mode lecteur — Mozilla Readability

- `@mozilla/readability`, licence Apache-2.0, <https://github.com/mozilla/readability>.
- Livré dans `inject/Readability.js` avec le texte de sa licence dans `inject/Readability-LICENSE.md` (et repris dans `ui/licenses/third-party.txt`).

## Installateur et mises à jour — Velopack

- `Velopack`, licence MIT, <https://github.com/velopack/velopack>.
- Assure l'empaquetage par utilisateur et la vérification des mises à jour des éditions hors Microsoft Store.

## Outils médias acquis à la demande (non redistribués avec Sol)

Lors d'un téléchargement vidéo ou d'une extraction audio initié par l'utilisateur, Sol peut télécharger à la demande depuis GitHub Releases (avec contrôle d'empreinte SHA-256) `yt-dlp` (Unlicense), `FFmpeg` (`FFmpeg-Builds` LGPL, licences conservées à l'extraction) et `Deno` (MIT). Aucun de ces binaires n'est inclus dans les paquets d'installation de Sol.
