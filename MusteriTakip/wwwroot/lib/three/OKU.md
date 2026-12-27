# Three.js 0.188.0 (MIT — LICENSE)

`three-0.188.0.min.js`, npm'deki `three@0.188.0` paketinden yalnız 3B önizlemenin kullandığı parçalar alınarak derlendi
(paketin kendisinde artık küçültülmüş dosya gelmiyor). Three.js kodunda değişiklik yok. Çalışırken internet gerekmez.

Yeniden derlemek için boş bir klasörde (`giris.js` = kullanılan parçaların listesi):

    npm i three@0.188.0 esbuild
    npx esbuild giris.js --bundle --minify --format=esm --target=es2020 --legal-comments=inline --outfile=three-0.188.0.min.js

Sürüm değişirse dosya adındaki sürüm ve `js/viewer3d-scene.js` başındaki import satırı da değişmeli.
