# Tiquetes aéreos

[![CI](https://github.com/Tomfmp2/sistema-gestion-tiquetes-aereos/actions/workflows/ci.yml/badge.svg)](https://github.com/Tomfmp2/sistema-gestion-tiquetes-aereos/actions/workflows/ci.yml)

Programa de consola para vender tiquetes de avión. El cliente escoge un vuelo, reserva, gana millas, las canjea por descuentos y hace su check-in. El agente reserva, cobra y hace el check-in de quien llega al mostrador. El administrador programa los vuelos y maneja aviones, rutas, tarifas, personal y usuarios.

C# con .NET 10, Entity Framework Core y MySQL. Las pantallas son de terminal, con Spectre.Console. Lo hicimos [entre tres](#quién-hizo-qué).

<img src="docs/recibo.png" width="480" alt="Recibo de una reservación de dos tiquetes: el canje de 25.000 millas descuenta el 10 % del primero">

## Verlo funcionando

Solo hace falta Docker.

```bash
git clone https://github.com/Tomfmp2/sistema-gestion-tiquetes-aereos.git
cd sistema-gestion-tiquetes-aereos
docker compose run --rm app
```

La primera vez crea la base con 18 vuelos para los próximos días. También crea la cuenta `ROOT` y muestra su contraseña una sola vez: cópiala si quieres ver la administración.

Trae cinco clientes de ejemplo, todos con la contraseña `12345`:

| Usuario | Millas | Qué puede probar |
| --- | ---: | --- |
| `luisa.herrera` | 42.500 | Canjear el 10 %, hacer check-in y cancelar para ver cómo vuelven las millas |
| `valentina.rios` | 95.000 | Canjear el 25 % |
| `carlos.mendoza` | 80.000 | Tiene justo lo que cuesta el 25 % |
| `mariana.torres` | 18.750 | No le alcanza: gana reservando hasta llegar a 25.000 |
| `sebastian.castro` | 10.000 | Ya gastó 500.000 en un vuelo gratis |

Para ver el mostrador, entra como `ROOT` y crea un usuario con rol Agente en Administración aeroportuaria, Usuarios.

Para borrar los datos y empezar de nuevo: `docker compose down -v`.

![Vuelos disponibles, con sus cupos](docs/vuelos.png)

## El recorrido de una reservación

```mermaid
stateDiagram-v2
    [*] --> Pendiente: reserva y gana millas
    Pendiente --> Confirmada: hace check-in o la confirma un agente
    Pendiente --> Expirada: vence el plazo o sale el vuelo
    Pendiente --> Cancelada: antes del vuelo
    Confirmada --> Cancelada: antes del vuelo
```

Al reservar se aparta un puesto de la clase elegida; la silla exacta se asigna en el check-in. Cancelar libera los puestos y devuelve las millas canjeadas.

![Pases de abordar después del check-in](docs/pase.png)

Cuánto se gana, cuánto cuesta cada descuento y qué pasa cuando alguien cancela o no llega está en [Programa de millas](docs/programa-de-millas.md).

## Decisiones

- **El último puesto se vende una sola vez.** Reservar bloquea el vuelo mientras cuenta los cupos: sillas del avión menos reservaciones activas. Una prueba pone a ocho personas a comprar el mismo puesto a la vez; una lo consigue y siete reciben el aviso.
- **El saldo de millas no se guarda, se suma.** Cada ganancia, canje o devolución es un movimiento que nunca se edita ni se borra.
- **Reservación, canje y millas se guardan juntos o no se guarda nada.** Si algo falla a mitad de camino, nadie pierde millas ni queda con medio tiquete.
- **Las contraseñas se guardan con PBKDF2-SHA256, 600.000 iteraciones.** Las versiones anteriores las tenían en texto; una base vieja se corrige sola al abrir el programa.
- **Los vuelos de ejemplo no caducan.** Cada día que se abre el programa completa los de los próximos nueve días.

## El código

```text
src/Modules/       Un módulo por tema: Flights, Reservations, MilesTransactions…
  Domain/            Reglas y valores válidos
  Application/       Casos de uso y servicios
  Infrastructure/    Tablas, repositorios y datos iniciales
  UI/                Pantallas
src/shared/        Conexión, menús, inicio de sesión y contraseñas
Migrations/        Cambios de la base de datos
tests/             Pruebas contra un MySQL de verdad
```

Las reglas de venta están en [`BookingService.cs`](src/Modules/Reservations/Application/Services/BookingService.cs) y las del check-in en [`SelfCheckinService.cs`](src/Modules/Checkins/Application/Services/SelfCheckinService.cs).

## Desarrollo

Con .NET 10 y Docker:

```bash
docker compose up --detach --wait   # MySQL en el puerto 3317
dotnet run                          # el programa, con esa base
dotnet test tests/Tiquetes.Tests    # 58 pruebas; necesitan Docker
```

Las pruebas levantan su propio MySQL. Algunas abren el programa y contestan sus menús como lo haría una persona: canjear millas, vender en el mostrador, programar un vuelo.

## Configuración

| Variable u opción | Para qué |
| --- | --- |
| `MYSQL_CONNECTION` | Usar otra base de MySQL. Probado con la 9.7 |
| `ROOT_PASSWORD` | Contraseña de `ROOT` al crearlo o restablecerlo, en vez de una generada |
| `PLAIN_CONSOLE=1` | Menús por número y sin colores. Se activa solo cuando no hay terminal |
| `--reset-root` | Nueva contraseña para `ROOT`, si se perdió |
| `--validate-mappings` | Compara el modelo del código con las tablas reales |

Las opciones van al final: `docker compose run --rm app --reset-root` o `dotnet run -- --reset-root`.

## Quién hizo qué

- **Alejandro Escobar:** la base común (menús, acceso y conexión), usuarios, roles, personas y direcciones.
- **Jeison Cristancho:** vuelos, tarifas, tiquetes, check-in, pagos y facturas.
- **Tomás Medina:** programa de millas, aerolíneas, aeropuertos, rutas, aviones, equipaje y personal.

Las reservaciones las hicimos entre los tres. En diciembre de 2026 Tomás lo retomó: contraseñas, reglas de venta, pruebas, Docker y este documento.

## Lo que no hace

- El pago se registra a mano: no hay pasarela.
- Cancelar un vuelo no cancela sus reservaciones; hay que cancelarlas para liberar las millas.
- Las horas van en UTC.
- El registro no comprueba el correo ni el documento.
