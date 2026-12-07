import type { RouteDef } from "../../kernel/router";
import { PlanPage } from "./PlanPage";

export const routes: RouteDef[] = [{ path: "/platform/plan", titleKey: "platform.menu.plan", permission: "platform.plan.read", component: PlanPage }];
