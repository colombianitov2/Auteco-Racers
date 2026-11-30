# Versión PC personal

La interfaz y recursos viven en `web/`. Se conservaron los sprites públicos de las cinco motos, barreras, previews, HUD, tipografía y decoraciones del proyecto Android. El APK anterior y los pilotos no se modificaron.

La puntuación se obtiene sólo por evitar barreras. Cada barrera se cuenta una vez cuando su borde superior cruza completamente la parte inferior de la moto. El marcador se satura en 9999, pero el juego y el contador interno siguen. El ritmo en el HUD es la cantidad de obstáculos superados durante una ventana móvil de hasta cinco segundos, dividida por su duración; no hay multiplicadores que contradigan la regla de un punto por obstáculo.

La velocidad inicial es 110 píxeles por segundo en la carretera lógica de 192×692. A los 30 segundos llega a168,5 y a los60 a254. La regla continua es `110 + 1,5t + 0,015t²`, sin máximo explícito. La separación de barreras se conserva en330píxeles: a mayor velocidad se cruzan más por segundo. La simulación integra por tiempo y por eventos de aparición; detecta colisiones por barrido entre posiciones, para que una barrera rápida no atraviese la moto entre cuadros. La dirección horizontal es350píxeles/s para conservar respuesta al controlar.

Se juega con flechas/A-D o botones táctiles. Espacio/Esc y PAUSA detienen la partida; cambiar de ventana o un bloqueo de cuadros superior a250ms también pausa. La pausa no suma tiempo ni avance. La cuenta3-2-1 también se pausa. El ranking conserva hasta1000partidas y muestra20; ordena puntaje descendente y duración ascendente.

Almacén nativo: GET `/api/scores` → `{scores,settings,warning}`; POST `/api/scores` acepta `{id,name,bike,score,elapsedMs,date,obstaclesPassed,maxSpeed}` y devuelve `{scores}`; POST `/api/settings` acepta `{name,selected}`. Las rutas son del origen virtual del ejecutable y no requieren Internet. Sólo si la vista de desarrollo devuelve404/405 se usa localStorage como alternativa; los errores reales de guardado se muestran al usuario.

Las imágenes de ítems desaparecen del juego porque ya no participan en las reglas. Las aceras que faltaban tienen un fondo y bordillos dibujados; los árboles y objetos originales siguen visibles. No hay puntuación invisible ni dependencias de imágenes externas.

Prueba del motor: `node tests/core.test.cjs`. Incluye barrido a alta velocidad, cruce lateral, pausa, cadencias30/60/144Hz, conteo individual de múltiples obstáculos y una carrera que supera10005barreras y confirma saturación9999sin detener la aceleración.

El pie incluye **Actualizar** y **Descargas**, vinculados a `https://github.com/colombianitov2/Auteco-Racers/releases/latest`. El modal del actualizador consulta GET `/api/update/check` y sólo inicia POST `/api/update/install` tras el clic explícito en **Descargar y actualizar**. No consulta actualizaciones al arrancar ni durante una partida. La interfaz pausa el juego al abrirse y conserva accesibilidad con Escape/Tab. `node tests/updater.test.cjs` comprueba disponibilidad, errores, bloqueo de doble instalación y navegación limitada al repositorio. La descarga, verificación y sustitución del EXE pertenecen al host nativo; el frontend no modifica archivos.
