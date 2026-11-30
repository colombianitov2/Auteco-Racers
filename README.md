# Auteco Racers

Versión personal para Windows del juego **Auteco Racers**, con partidas ilimitadas, puntajes locales y sin correo ni contraseña. Es un proyecto independiente y no es el concurso oficial ni participa en su ranking.

## Descargas

**[Descargar el ejecutable portable](https://github.com/colombianitov2/Auteco-Racers/releases/latest/download/Auteco-Racers-Portable.exe)** · [Ver todas las versiones](https://github.com/colombianitov2/Auteco-Racers/releases)

Abre el `.exe` directamente, sin instalador. Requiere Windows 10/11 de 64 bits y Microsoft Edge WebView2 Runtime, incluido en los Windows recientes. El juego incluye su runtime .NET y todos sus recursos gráficos; jugar no necesita Internet. En equipos con varias pantallas abre en la pantalla 1.

## Cómo jugar

- Escoge una de las cinco motos y pulsa JUGAR.
- Mantén pulsadas las flechas izquierda/derecha o A/D para moverte; también hay controles en pantalla.
- Cada barrera que dejas completamente atrás suma **1 punto**. A mayor velocidad pasan más barreras por segundo y puedes sumar más puntos en el mismo tiempo.
- El marcador llega a **9999**. El juego continúa y la velocidad sigue creciendo sin un máximo programado.
- Empieza a 110 píxeles por segundo y acelera progresivamente; la simulación es independiente de la frecuencia de pantalla.
- Espacio o Esc: pausa/continuar. F11: pantalla completa. Cambiar de ventana pausa la partida.

## Actualizar conservando puntajes

Pulsa **ACTUALIZAR** dentro del juego. Consultará las versiones de este repositorio y mostrará si existe una nueva. Al pulsar **DESCARGAR Y ACTUALIZAR**, descarga el ejecutable publicado, verifica su SHA-256, cierra esta ventana, reemplaza el programa y lo vuelve a abrir. Conserva una copia del ejecutable anterior para recuperar la versión previa si falla el reemplazo.

Los puntajes y tu apodo se guardan en **`Auteco Racers - Datos/partidas.json`**, junto al ejecutable, con una copia `.bak`. El actualizador no borra esa carpeta. Para llevarte el juego con sus puntajes a otra carpeta o USB, cierra el juego y mueve juntos el ejecutable y `Auteco Racers - Datos`.

Las copias del programa anterior se conservan dentro de `Auteco Racers - Datos/Actualizaciones`, para que no aparezcan como archivos blancos adicionales en el escritorio. No necesitas abrirlas para jugar.

El historial conserva las últimas 1000 partidas y muestra las mejores 20, ordenadas por puntaje y, en empate, menor tiempo. Las consultas y descargas de actualización requieren Internet; el resto del juego funciona sin conexión.

## Compilar

Necesitas .NET SDK 8, Node.js para las pruebas y Windows para generar el ejecutable:

```powershell
node --test tests/core.test.cjs tests/app.test.cjs tests/updater.test.cjs
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

El resultado está en `dist/Auteco Racers Portable.exe`. Es un único ejecutable autocontenido de .NET que utiliza el WebView2 del sistema. El servidor de la interfaz es virtual y está dentro del proceso: no abre puertos ni publica tus puntajes.

El código de la interfaz está en `web/`; el contenedor y almacenamiento de Windows, en `native/`. El APK y el piloto experimental de otros proyectos no forman parte de este repositorio.

## Publicar una versión

Actualiza `Version` en `native/AutecoRacersPortable.csproj`, compila y ejecuta las pruebas. Publica en Releases el archivo `Auteco-Racers-Portable.exe` y `SHA256SUMS.txt` con una línea `SHA256  Auteco-Racers-Portable.exe`. El botón ACTUALIZAR usa la última versión estable publicada de este repositorio, nunca ramas de desarrollo ni versiones preliminares.

## Recursos y autoría

Los nombres comerciales, marcas, imágenes de las motos y gráficos originales conservados pertenecen a sus respectivos titulares. Este repositorio documenta una adaptación personal; no representa a Auteco y no concede una licencia sobre esos recursos. La interfaz, el contenedor portable y las reglas nuevas están separados del servicio del concurso: no inician sesión, no envían puntuaciones a Auteco y no alteran intentos oficiales.
