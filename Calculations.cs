using MySqlConnector;

public static class Calculations
{
    public static decimal OrderTotal(MySqlConnection c, int orderId)
    {
        // Суммируем по строкам заказа: количество * (материалы + операции)
        // v_product_cost уже содержит раздельно агрегированные материалы и операции
        var rows = Database.Rows(c, @"
            SELECT COALESCE(SUM(l.quantity * (p.material_cost + p.operation_cost)), 0) AS total
            FROM order_lines l
            JOIN v_product_cost p ON p.id = l.product_id
            WHERE l.order_id = @id", ("@id", orderId));

        if (rows.Count == 0 || rows[0]["total"] == DBNull.Value) return 0m;

        decimal total = Convert.ToDecimal(rows[0]["total"]);
        return Math.Round(total, 2, MidpointRounding.AwayFromZero);
    }
}