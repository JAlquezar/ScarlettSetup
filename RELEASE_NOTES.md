# Scarlett Setup v1.2.1

El instalador encuentra el Launcher y el Server aunque GitHub no responda a la primera.

## Arreglado

- GitHub admite pocas consultas por hora desde una misma conexión. Si se agotaban, el instalador decía que no había ninguna versión publicada. Ahora la busca también en la página pública.
- El Launcher y el Server se descargan solo de GitHub.
- Si aun así no encuentra la versión, el aviso dice que puede ser tu conexión.

## A tener en cuenta

- El instalador no se actualiza solo. Si tienes uno descargado de antes y vas a instalar, usa este.
- Con las consultas agotadas, algún port puede no descargarse. El instalador lo dice, termina lo demás, y el Launcher lo instala después.

## English

- Setup finds the launcher and the server also when GitHub has answered too many questions from your connection. Before, it said that there was no published version.
- The launcher and the server are downloaded only from GitHub.
- If it still cannot find them, the message tells you to check your connection.
- Setup does not update itself: if you have an older one, download this one before you install.

## Estado

| Comprobación | Resultado |
|---|---|
| Compilado | Sí |
| Tests automáticos | Sí, 55 de 55 |
| Descarga de Launcher v2.22.0 y Server v2.27.0 con las consultas agotadas a propósito | Sí, con sus sumas comprobadas. Sin pasar por la ventana |
| Textos en portugués revisados por alguien que lo hable | No |
