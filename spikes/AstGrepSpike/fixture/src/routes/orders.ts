import { db } from "../db";

export function listOrders() {
  return db.query("select * from orders");
}
