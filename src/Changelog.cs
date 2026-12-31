namespace ValleTokens
{
    // Novedades de cada versión. Cada versión nueva lleva su entrada ARRIBA y sube AssemblyVersion en Program.cs.
    static class Changelog
    {
        public class Entry
        {
            public string Version, Date, Title;
            public string[] Items;
        }

        public static readonly Entry[] All =
        {
            new Entry
            {
                Version = "1.1.1", Date = "31 de diciembre de 2026", Title = "Los tokens, al momento",
                Items = new[]
                {
                    "Contar los tokens de Claude Code ya no hace trabajar al equipo cada 5 minutos: de cada conversación solo se lee lo que se ha añadido, no todo otra vez.",
                    "Al arrancar, los límites salen enseguida, sin esperar a que se cuenten los tokens. Esa primera cuenta también es más rápida.",
                }
            },
            new Entry
            {
                Version = "1.1.0", Date = "30 de diciembre de 2026", Title = "Diseño nuevo, permisos y avisos",
                Items = new[]
                {
                    "Un icono por programa: el bichito es Claude y el otro es Codex. La barra de debajo es lo que te queda.",
                    "Ventana nueva, más compacta y en oscuro (en «Más» se puede poner en claro). Lo que antes estaba en el clic derecho está ahora en «Más»; para actualizar los datos al momento, F5 con la ventana abierta.",
                    "Permisos: cuando Claude Code o Codex necesitan tu permiso, sale una burbuja a la derecha que se queda hasta que respondes. También sirve para las preguntas y los planes de Claude. Con la × se quita sin contestar, y si contestas en Claude se quita sola.",
                    "Si hay varias se ven todas a la vez: las que no caben abiertas quedan plegadas, con el nombre de su sesión. Si un comando es largo, dice cuántas líneas faltan por ver.",
                    "«No volver a preguntar» solo sale para archivos y webs concretos, y dice exactamente qué deja de preguntar. Nunca para comandos.",
                    "Nunca decide sola: si algo falla, la aplicación pregunta en su ventana, como siempre. Si no entiende una petición entera, no deja permitirla: te lleva a la aplicación.",
                    "Sesiones terminadas: un aviso con su título y cómo acaba la respuesta. Se queda hasta que entras en ella, y con un clic te lleva allí. Si Claude ha dejado algo trabajando, espera a que acabe.",
                    "Reinicios extra: avisa cuando Claude o Codex anuncian o hacen uno para todos. Datos de The Reset Index.",
                    "Permisos, sesiones terminadas y reinicios extra vienen desactivados y se activan en «Más». En Codex hay que confiar una vez en los dos primeros, en sus ajustes, en Hooks.",
                }
            },
            new Entry
            {
                Version = "1.0.1", Date = "14 de diciembre de 2026", Title = "Código de color y más claro lo que queda",
                Items = new[]
                {
                    "Código de color según lo que te queda de cada límite: amarillo con el 20 % o menos, naranja con el 10 % y rojo con el 5 %. Se ve en las barras, en el porcentaje y en el icono.",
                    "Avisa cada vez que un límite cambia de color.",
                    "Cada límite dice «gastado» junto al porcentaje y, debajo, cuánto te queda.",
                    "La hora de reinicio, más corta: «Se reinicia en 2 h 32 min (0:16)».",
                    "Con el clic derecho en el icono puedes elegir si su número es lo gastado (sube hasta 100) o lo que te queda (baja hasta 0).",
                    "Al pasar el ratón por el icono, el desglose dice si es lo gastado o lo que queda.",
                }
            },
            new Entry
            {
                Version = "1.0.0", Date = "14 de diciembre de 2026", Title = "Primera versión",
                Items = new[]
                {
                    "Icono junto al reloj con el porcentaje más alto que llevas gastado, en verde, naranja o rojo.",
                    "Al pulsarlo: los límites de 5 horas y semanales de Claude (y los de cada modelo) y de Codex, con la hora a la que se reinician.",
                    "Tokens de Claude Code gastados hoy y en los últimos 7 días en este equipo.",
                    "Avisa al pasar del 80 % y del 95 % de un límite.",
                    "Se actualiza sola desde GitHub.",
                }
            },
        };
    }
}
