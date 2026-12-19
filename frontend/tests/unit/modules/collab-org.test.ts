import { describe, expect, it } from "vitest";
import { orgName, orgTeam, orgTitle } from "@modules/collab/CollabOrg";

const agent = { id: 1, kind: "agent" as const, name: "Synapse · Engineering (AI agent)", roleName: "Agent · Engineering" };
const person = { id: 2, kind: "person" as const, name: "Ada Lovelace", roleName: "Member", department: "Data" };

describe("org chart naming", () => {
    it("shows only the part before · as an agent's name, so name and title do not repeat", () => {
        expect(orgName(agent)).toBe("Synapse");
        expect(orgName({ ...agent, name: "Bot (AI agent)" })).toBe("Bot");
        expect(orgName(person)).toBe("Ada Lovelace");
    });
    it("uses the part after · as an agent's title, empty without one", () => {
        expect(orgTitle(agent)).toBe("Engineering");
        expect(orgTitle({ ...agent, name: "Bot (AI agent)" })).toBe("");
    });
    it("uses department, else role, as a person's title", () => {
        expect(orgTitle(person)).toBe("Data");
        expect(orgTitle({ ...person, department: null })).toBe("Member");
    });
    it("groups by role name", () => {
        expect(orgTeam(agent)).toBe("Agent · Engineering");
        expect(orgTeam({ ...person, roleName: null })).toBe("Other");
    });
});
