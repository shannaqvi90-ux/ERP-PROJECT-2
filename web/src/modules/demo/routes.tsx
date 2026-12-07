import type { RouteDef } from "../../kernel/router";
import { NotesPage } from "./NotesPage";

export const routes: RouteDef[] = [{ path: "/demo/notes", titleKey: "demo.menu.notes", permission: "demo.notes.read", module: "demo", component: NotesPage }];
