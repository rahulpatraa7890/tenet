import { orderRepository } from "../repositories/orders";

export function listPayments() {
  console.log("listing");
  return orderRepository.list();
}
