# Código de Filee

`Filee.Core` y `Filee.Engines` son copias de https://github.com/KnifeLemon/Filee (licencia MIT, en `LICENSE`).

- Commit: `0823374c631cb879560ec5a298766ee57a4eb100` (2026-12-09)
- `THIRD-PARTY-NOTICES.md` es el de Filee: lista las bibliotecas que usan estos dos proyectos.

## Cambios

Solo uno, para no mezclar archivos temporales con un Filee instalado en el mismo PC:

- `Filee.Core/Platform/WorkFolders.cs`: la carpeta temporal de Windows es `%TEMP%\AllFiles`.

`Directory.Build.props` es nuestro y sustituye al de Filee. No cambies nada más aquí: lo propio va en `src/`, y así se puede actualizar copiando una versión nueva.
