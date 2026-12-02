# Corrector Español para Windows

Corrector ortográfico de escritorio con diccionario de español de Windows, reglas editables y sugerencias. Aplica correcciones claras al terminar la palabra cuando reconoce el cuadro de escritura. El instalador permite activar el inicio automático al entrar en Windows.

## Instalación

1. Abre la [última versión publicada](https://github.com/Andrypng1/corrector-espanol/releases/latest).
2. En **Assets**, descarga `Instalar-Corrector-Espanol-1.6.2.exe`.
3. Ejecuta el instalador. Marca **Iniciar automáticamente al entrar en Windows** si quieres que el corrector se abra al iniciar sesión.

Después de instalarlo, encontrarás el icono verde del corrector junto al reloj de Windows.

## Compilación

Ejecuta `.Compilar.ps1` desde PowerShell en Windows con .NET Framework y sus componentes de UI Automation. El script genera el ejecutable y el instalador en `build`, y ejecuta la prueba interna del paquete.
