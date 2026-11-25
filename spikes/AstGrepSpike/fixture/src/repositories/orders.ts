import { db } from "../db";

export const orderRepository = {
  list: () => db.query("select * from orders"),
};
