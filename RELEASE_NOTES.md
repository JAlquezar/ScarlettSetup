# Scarlett Setup v1.1.0

El instalador ofrece los ports que hoy se usan. Los siete de antes ya no se podían descargar. Instala Scarlett Launcher y Scarlett Server en su última versión publicada, como siempre.

## Nuevo

- **15 ports para instalar**, los mismos del Launcher: VODKA Continued, Suspect, Darner, Mandy, Clancy, Larp More Better, VIctory Bogdy, Coroq, Tequila, Yotikz, Palmline, VCRR, DarlingLucia, ReVIve y Merlin. Solo salen los que admite tu tarjeta, con una frase que explica cada uno.
- **Recomendación nueva:** VODKA Continued en NVIDIA y AMD, y Suspect en Intel.
- **Ya no dependen de GitHub.** Se descargan de donde publica cada autor: GitHub, Forgejo, GitLab o Radicle. Una descarga cortada sigue por donde iba.
- **Librerías incluidas:** si un port no trae las de Microsoft, NVIDIA, AMD o Intel que necesita, el instalador las añade.
- **La lista se actualiza sola.** Es la misma del Launcher, así que un port nuevo no obliga a descargar otro instalador.

## Cambia

- **Si tienes un port antiguo, se sigue importando.** Con su programa, tal como está. Si en la carpeta solo quedan tus partidas y mods, los lleva a un port que se pueda instalar. Del VODKA original también se aprovechan los shaders.
- **Si el port falla, el resto queda instalado.** Antes terminaba diciendo que todo estaba listo. Ahora dice qué ha pasado y cómo instalarlo desde el Launcher.
- **Repetir el asistente ya no pierde los ports instalados** si los tenías en otra carpeta.
- Al importar sobre un port con partidas, las que había se guardan aparte.
- Las listas desplegables se leen: antes salían en blanco sobre blanco.

## A tener en cuenta

- El instalador 1.0.0 no se actualiza solo. Quien lo tenga guardado debe descargar este.
- WingVIn y PengVIn no salen: el primero hay que bajarlo de su web y el segundo es para Linux.

## English

- Setup now offers the 15 ports people use today, among them VODKA Continued, Suspect, Darner, Mandy, Clancy and Coroq. You only see the ones your card supports.
- Ports are downloaded from wherever each author publishes: GitHub, Forgejo, GitLab or Radicle. The libraries a port needs are added for you.
- Old ports can still be imported. If only your saves and mods are left, they go to a port that can be installed.
- If a port cannot be downloaded, everything else is still installed and Setup tells you what happened.
- Setup 1.0.0 does not update itself: download this one.
- Installing has been checked for the 15 ports. Playing with them has not been checked yet.

## Estado

| Comprobación | Resultado |
|---|---|
| Compilado | Sí |
| Tests automáticos | Sí, 49 de 49 |
| Instalación real de los ports, desde el sitio de cada autor | Sí, 15 de 15, en Windows 10 con RTX 4070 Ti. Scarlett Launcher los reconoce. Sin ejecutarlos |
| Asistente completo | Sí, una instalación nueva y una importación de VODKA |
| Tarjetas AMD e Intel | Solo con tests automáticos |
| Validado en partida | No |
