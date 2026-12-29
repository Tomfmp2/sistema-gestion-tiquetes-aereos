using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace sistema_gestor_de_tiquetes_aereos.Migrations
{
    /// <inheritdoc />
    public partial class RepairRouteMilesAndDemoRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // En una instalación nueva UpdateExistingRouteMiles corre antes de que existan las rutas:
            // quedaban con 0 millas y ninguna reservación las sumaba.
            migrationBuilder.Sql("UPDATE routes SET Miles = distance_km * 10 WHERE Miles = 0 AND distance_km IS NOT NULL;");

            // Los clientes de demostración se creaban con el primer rol que no fuera administrador, que es «Agente».
            migrationBuilder.Sql(
                """
                UPDATE users
                JOIN persons ON persons.id = users.person_id
                JOIN system_roles AS wrong_role ON wrong_role.id = users.role_id
                JOIN system_roles AS client_role ON client_role.name = 'Cliente'
                SET users.role_id = client_role.id
                WHERE persons.document_number LIKE 'CC-DEMO-%' AND wrong_role.name = 'Agente';
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Son correcciones de datos: no hay un estado anterior que valga la pena recuperar.
        }
    }
}
