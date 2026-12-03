@echo off
rem simula un build con progreso en la isla
rem corre Delos primero y luego este script

set URL=http://localhost:4510/activities

for %%p in (0 0.15 0.3 0.45 0.6 0.75 0.9 1) do (
  curl -s -X POST %URL% -H "Content-Type: application/json" -d "{\"id\":\"demo\",\"title\":\"Compilando Delos\",\"subtitle\":\"Release x64\",\"progress\":%%p,\"glyph\":\"E7C1\",\"source\":\"demo\"}" >nul
  timeout /t 1 /nobreak >nul
)

rem una segunda actividad sin progreso que se quita en 8 segundos
curl -s -X POST %URL% -H "Content-Type: application/json" -d "{\"title\":\"Junta en 5 min\",\"subtitle\":\"Teams\",\"glyph\":\"E787\",\"ttl\":8}" >nul

echo Listo
