# Programa de millas

Cómo se ganan, se canjean y se devuelven las millas, y por qué funciona así.

## Reglas

**Ganar.** Al reservar, cada tiquete acredita los kilómetros de la ruta por diez. Bogotá–Medellín son 215 km: 2.150 millas por pasajero, para quien hace la reservación.

**Canjear.** Hay cuatro tramos. El descuento cae sobre el primer tiquete de la reservación; los demás pagan su tarifa completa.

| Millas | Descuento |
| ---: | --- |
| 25.000 | 10 % |
| 80.000 | 25 % |
| 150.000 | 50 % |
| 500.000 | Tiquete gratis |

**Devolver.** Lo que pasa con las millas depende de cómo termina la reservación:

| Qué pasó | Las que ganó | Las que canjeó |
| --- | --- | --- |
| La canceló antes del vuelo | Se retiran | Vuelven |
| Se venció el plazo para confirmarla | Se retiran | Vuelven |
| El vuelo salió y nadie hizo check-in | Se retiran | Se pierden |

Las dos últimas se revisan al entrar a Reservaciones, no en segundo plano.

## Un ejemplo

Luisa tiene 42.500 millas, canjea 25.000 y reserva dos puestos en un vuelo Bogotá–Medellín: ejecutiva para Luisa (320.000) y económica para Beto (180.000).

| | |
| --- | ---: |
| Total sin descuento | 500.000 |
| 10 % del primer tiquete | −32.000 |
| Total a pagar | 468.000 |
| Millas que gana (2 × 2.150) | +4.300 |
| Saldo final | 21.800 |

Si después cancela, el saldo vuelve a 42.500.

## Cómo está hecho

**El saldo no se guarda: se suma.** `miles_transactions` es un libro de movimientos, positivos y negativos, que nunca se editan ni se borran. Devolver millas es escribir el movimiento contrario, así que siempre se puede explicar de dónde sale un saldo.

**Todo ocurre en una sola transacción.** Reservación, canje y millas ganadas se guardan juntos o no se guarda nada (`BookingService.BookAsync`).

**Un canje bloquea la fila del cliente.** Sin eso, dos terminales leerían el mismo saldo y lo gastarían dos veces. Hay una prueba que lo intenta.

**Devolver dos veces no da el doble.** Se anula el neto de los movimientos de esa reservación; en la segunda vez el neto ya es cero.

**Los descuentos solo salen de la lista de tramos.** `MilesDiscountTier` tiene el constructor privado: una pantalla no puede pedir un porcentaje que no exista.

## Lo que hay que saber

- Las millas se ganan al reservar, no al volar. Si alguien las gasta y luego cancela la reservación que se las dio, el saldo puede quedar en negativo hasta que vuelva a ganar.
- Un administrador puede sumar o descontar millas a mano. Queda como un movimiento más, sin reservación.
- Los reportes (quién acumula más, quién canjea más, aerolíneas, rutas y viajeros frecuentes) cuentan el neto: una reservación cancelada no infla el ranking.
