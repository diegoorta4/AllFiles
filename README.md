# AllFiles

Aplicación para Android que convierte archivos. Por ahora, PDF, Word e imágenes; el objetivo es que convierta todo tipo de archivos. Todo se hace en el móvil: ningún archivo se sube a Internet. Sin anuncios, sin cuentas y sin pedir permisos.

## Qué hace

- **PDF → Word** (`.docx`): texto editable, títulos, imágenes y tablas, con líneas o sin ellas. Un PDF escaneado se queda en imágenes, y la aplicación lo avisa.
- **Word → PDF** (`.docx` y `.docm`): con listas, tablas, imágenes, encabezados, pies y notas.
- **Imágenes** (JPG, PNG, WebP, GIF, BMP, HEIC y AVIF) **→ PDF, JPG, PNG o WebP**: las fotos salen derechas y sin sus metadatos, como el lugar donde se hicieron. Varias imágenes se juntan en un solo PDF, una por página y en el orden en que llegan.
- Guarda, abre o comparte el resultado. También recibe archivos que se comparten desde otras aplicaciones, y documentos que se abren desde ellas.
- Español, inglés, catalán, francés, alemán, italiano y portugués.

## Límites conocidos

- Los `.doc` anteriores a 2007 y los documentos con contraseña no se convierten: la aplicación explica por qué.
- Word → PDF: el color de fondo de un párrafo no sale, y las fuentes de Microsoft se cambian por otras con las mismas medidas (Calibri por Carlito, Arial por Liberation Sans…).
- PDF → Word: una imagen con texto alrededor pasa a su propia línea, y los encabezados y pies repetidos no se conservan.
- Imágenes: HEIC necesita Android 9 o posterior, y AVIF, Android 12. De un GIF animado solo se convierte la primera imagen. Al cambiar de formato, el máximo son 120 megapíxeles (un JPG a PDF no tiene ese límite), y WebP no pasa de 16 383 píxeles por lado.
- Varias imágenes a la vez solo se convierten en un PDF, no cada una a otro formato, y las páginas no se pueden reordenar en la aplicación.

## Próximas fases

1. Publicación en Google Play.
2. Firmar PDF, con el código de FirmarPDF.
3. Más formatos, poco a poco: Excel, PowerPoint, audio, vídeo…
4. Unir y dividir PDF.

## Desarrollo

Necesita el SDK de .NET 10, `dotnet workload install android`, el SDK de Android y el JDK 21 (sirve el de Android Studio):

```powershell
dotnet test tests/AllFiles.Mobile.Tests
dotnet build src/AllFiles.Android -c Release -r android-arm64 -p:RuntimeIdentifiers= "-p:JavaSdkDirectory=C:\Program Files\Android\Android Studio\jbr"
```

Con `ALLFILES_SCREENSHOTS` apuntando a una carpeta, los tests guardan allí una imagen de cada pantalla.

| Carpeta | Contenido |
|---|---|
| `src/AllFiles.Documents` | El conversor. Sin interfaz ni programas externos. |
| `src/AllFiles.Mobile` | La interfaz, con Avalonia. Los textos están en `Assets/Languages`. |
| `src/AllFiles.Android` | Lo propio de Android: abrir, compartir, leer HEIC e icono. |
| `src/AllFiles.Core`, `src/AllFiles.App` | Prototipo para Windows, parado. Necesita `tools/fetch-engines.ps1`. |
| `vendor/Filee` | Código de Filee. No se modifica: ver [ORIGEN.md](vendor/Filee/ORIGEN.md). Los dos archivos que hubo que cambiar están copiados en `src/AllFiles.Documents/FileeParts`. |
| `design` | Icono. |

## Licencia

MIT. Consulta [LICENSE](LICENSE).

La lectura de PDF y Word y la escritura de Word son de [Filee](https://github.com/KnifeLemon/Filee), de Myeonggu Kim (KnifeLemon) y colaboradores, con licencia MIT. Lo demás está en [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) y, para el prototipo de Windows, en [vendor/Filee/THIRD-PARTY-NOTICES.md](vendor/Filee/THIRD-PARTY-NOTICES.md).
