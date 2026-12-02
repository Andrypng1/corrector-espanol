# Corrector Español para Windows

Corrector ortográfico de escritorio con diccionario de español de Windows, reglas editables y sugerencias. Aplica correcciones claras al terminar la palabra cuando reconoce el cuadro de escritura. El instalador permite activar el inicio automático al entrar en Windows.

## Instalación

Abre [el instalador para Windows](distribucion/Instalar-Corrector-Espanol-1.6.2.exe) y elige si quieres que el programa se ejecute al iniciar sesión. Encontrarás los controles del corrector en el icono verde junto al reloj. F9 deshace la última corrección inmediatamente después de aplicarse.

La detección automática se probó con entrada simulada en WhatsApp Beta y Brave. El comportamiento en otros cuadros de escritura depende de cómo cada aplicación exponga el campo a Windows. La versión 1.6.2 incluye **Diagnóstico de teclado** para investigar fallos con el teclado físico. El informe incluye contadores y estados, sin el texto escrito.

## Compilación

Ejecuta `.Compilar.ps1` desde PowerShell en Windows con .NET Framework y sus componentes de UI Automation. El script genera el ejecutable y el instalador en `build`, y ejecuta la prueba interna del paquete.
