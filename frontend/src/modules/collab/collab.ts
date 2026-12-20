import m from "mithril";
import { HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/** CollabIQ: shared types, API calls and the live connection (chat messages). */
export namespace Collab {
    export type ChatEvent = { channelId: string; message: ChatMessage; changed?: boolean; parent?: ChatMessage | null };
    export type Product = {
        id: string;
        name: string;
        kit: string;
        note?: string | null;
        symbol?: string | null;
        color?: string | null;
    };
    export type Attendee = { email: string; name?: string | null; status: string; agent?: boolean; joinedAt?: string | null };
    export type Meeting = {
        id: string;
        title: string;
        agenda?: string | null;
        startsAt: string;
        endsAt: string;
        timeZone?: string | null;
        status: "scheduled" | "cancelled";
        joinUrl: string;
        organizer?: string | null;
        isOrganizer: boolean;
        attendees: Array<Attendee>;
        inviteLog?: string | null;
    };
    export type Status = {
        configured: boolean;
        mail: boolean;
        calendar: boolean;
        meet: boolean;
        mailDomain: string;
        webmailUrl?: string | null;
        meetUrl: string;
    };
    export type Overview = {
        mailbox?: string | null;
        unreadMail?: number | null;
        unreadChat: number;
        next?: Meeting | null;
        upcoming: number;
        recordings: number;
    };
    export type Address = { name?: string | null; email: string };
    export type Folder = { name: string; label: string; role: string; unread: number; total: number };
    export type MessageRow = {
        uid: number;
        from?: Address | null;
        to: Array<Address>;
        subject: string;
        date: string;
        preview: string;
        seen: boolean;
        flagged: boolean;
        attachments: number;
        invite: boolean;
        messageId?: string | null;
        thread?: string;
    };
    export type Invite = {
        method?: string;
        uid?: string;
        summary?: string;
        start?: string;
        end?: string;
        location?: string;
        meetingId?: string | null;
        meetingStatus?: string | null;
        /** the meeting's own title / agenda / people (organizer + attendees), when known */
        title?: string | null;
        agenda?: string | null;
        people?: Array<Address>;
    };
    export type Message = {
        uid: number;
        folder: string;
        from?: Address | null;
        to: Array<Address>;
        cc: Array<Address>;
        replyTo: Array<Address>;
        subject: string;
        date: string;
        html?: string | null;
        text?: string | null;
        attachments: Array<{ index: number; name: string; type: string }>;
        invite?: Invite | null;
    };
    export type CalEvent = {
        id: string;
        meetingId?: string | null;
        seriesId?: string | null;
        repeat?: string | null;
        title: string;
        start: string;
        end: string;
        status: string;
        joinUrl?: string | null;
        organizer?: string | null;
        isOrganizer: boolean;
        response: string;
        attendees: Array<Attendee>;
        agenda?: string | null;
        source: "collabiq" | "calendar";
    };
    export type InboxBrief = {
        headline: string;
        summary?: string;
        items?: Array<{ uid: number; gist: string; action: "reply" | "schedule" | "read" | "fyi"; why?: string; urgency?: "high" | "normal" | "low" }>;
    };
    export type MeetingBrief = {
        summary: string;
        prep?: Array<string>;
        openItems?: Array<{ task: string; owner?: string | null }>;
        questions?: Array<string>;
        context?: Array<{ kind: string; title: string; detail?: string }>;
    };
    /** Org chart member (GET /collab/org): description only for AI agents */
    export type OrgMember = {
        id: number;
        name: string;
        kind: "person" | "agent";
        roleName?: string | null;
        department?: string | null;
        picture?: string | null;
        reportsTo?: number | null;
        /** active members reporting to this member (0 when none) */
        directReports?: number;
        description?: string;
    };
    /** An AI agent offered in the meeting guest picker. */
    export type GuestAgent = { id: number; name: string; shortName: string; email: string; agent: true };
    export type Person = { id: number; name: string; email: string; mailbox?: string | null; online?: boolean };

    /** Find a time: free/busy only, nothing else about anybody's calendar */
    export type FoundPerson = { userId: number; name: string; free: boolean; zone: string; offset: string; local: string; localEnd: string; clocksChange: boolean };
    export type FoundSlot = { start: string; end: string; free: number; total: number; people: Array<FoundPerson> };
    export type FindResult = {
        slots: Array<FoundSlot>;
        nearMisses: Array<FoundSlot>;
        blockers: Array<{ userId: number; name: string; text: string }>;
        skipped: Array<string>;
        minutes: number;
        days: number;
        people: Array<{ userId: number; name: string; zone: string }>;
    };
    export type WorkingHours = { userId: number; timeZone: string; days: Array<number>; start: number; end: number; isDefault: boolean };
    export type PollRow = { id: string; title: string; minutes: number; status: "open" | "closed"; organizer: string; isOrganizer: boolean; people: number; answered: boolean; meetingId?: string | null };
    export type PollSlot = {
        id: string;
        start: string;
        end: string;
        yes: number;
        maybe: number;
        no: number;
        score: number;
        mine?: "yes" | "maybe" | "no" | null;
        answers?: Array<{ userId: number; name: string; answer?: "yes" | "maybe" | "no" | null }> | null;
    };
    export type Poll = {
        id: string;
        title: string;
        minutes: number;
        status: "open" | "closed";
        isOrganizer: boolean;
        organizer: string;
        meetingId?: string | null;
        chosenSlotId?: string | null;
        people: Array<{ userId: number; name: string }>;
        slots: Array<PollSlot>;
    };
    /** An active AI agent, offered when starting a new message. */
    export type Agent = {
        id: number;
        name: string;
        team?: string | null;
        title: string;
        responsibilities: string;
        responsible?: { id: number; name: string } | null;
    };
    export type Channel = {
        id: string;
        kind: "channel" | "dm" | "meeting";
        name: string;
        topic?: string | null;
        private: boolean;
        meetingId?: string | null;
        member: boolean;
        unread: number;
        mentions: number;
        people?: Array<number> | null;
        lastMessageAt: string;
    };
    export type Link = {
        kind: "recording" | "file" | "upload" | string;
        id: string;
        title: string;
        contentType?: string | null;
        size?: number | null;
    };
    export type Huddle = {
        id: string;
        channelId: string;
        active: boolean;
        startedBy: number;
        startedByName?: string | null;
        startedAt: string;
        endedAt?: string | null;
        endedReason?: string | null;
        durationSeconds: number;
        people: Array<{ id: number; name: string }>;
        count: number;
        notesOn: boolean;
        notesBy?: number | null;
        notesByName?: string | null;
    };
    export type HuddleJoin = { huddle: Huddle; room: string; joinUrl?: string | null; created: boolean };
    export type Reaction = { emoji: string; count: number; mine: boolean; names: Array<string> };
    export type ChatMessage = {
        id: number;
        userId: number;
        author: string;
        image?: string | null;
        body: string;
        parentId?: number | null;
        createdAt: string;
        editedAt?: string | null;
        deleted: boolean;
        links?: Array<Link> | null;
        replyCount: number;
        lastReplyAt?: string | null;
        replyUsers?: Array<string> | null;
        mentionsMe: boolean;
        pinned?: boolean;
        reactions: Array<Reaction>;
    };
    export type Recording = {
        id: string;
        title: string;
        source: string;
        sourceUrl?: string | null;
        startedAt: string;
        durationSeconds: number;
        meetingId?: string | null;
        videoFileId?: string | null;
        notesFileId?: string | null;
        summary?: string | null;
        status: "uploaded" | "transcribing" | "summarizing" | "ready" | "failed";
        error?: string | null;
        userId: number;
        hasThumb?: boolean;
        hasCamera?: boolean;
        visibility?: "private" | "company";
        viewCount?: number;
    };
    export type RecordingRow = { recording: Recording; owner?: string | null; comments: number; mine: boolean };
    export type Chapter = { start: number; title: string };
    export type Notes = {
        title?: string | null;
        summary?: string;
        chapters?: Array<Chapter>;
        decisions?: Array<string>;
        actionItems?: Array<{ task: string; owner?: string | null; due?: string | null; at?: number | null }>;
        questions?: Array<string>;
        topics?: Array<string>;
    };
    export type Comment = {
        id: number;
        userId: number;
        author: string;
        at: number;
        body?: string | null;
        emoji?: string | null;
        createdAt: string;
    };
    export type RecordingDetail = {
        recording: Recording;
        transcript: Array<Segment>;
        notes?: Notes | null;
        owner?: string | null;
        mine: boolean;
        meeting?: { id: string; title: string } | null;
        comments: Array<Comment>;
        viewers: Array<{ name: string; at: string; watched: number }>;
        trims?: TrimState;
        summaryPending?: boolean;
    };
    export type TrimState = { trims: Array<{ id: number; start: number; end: number }>; canTrim: boolean };
    export type RecordingSearch = {
        query: string;
        results: Array<{
            id: string;
            title: string;
            startedAt: string;
            durationSeconds: number;
            owner?: string | null;
            hits: Array<{ where: "title" | "transcript" | "notes" | "comment"; at?: number | null; text: string }>;
        }>;
    };
    export type ClipAudience = {
        canPlay: Array<{ id: number; name: string }>;
        cannotPlay: Array<{ id: number; name: string }>;
        visibility: string;
        channelName: string;
        isPublic: boolean;
        kind: string;
    };
    export type Clip = {
        id: string;
        recordingId: string;
        title: string;
        start: number;
        end: number;
        durationSeconds: number;
        hasCamera: boolean;
        cuts: Array<{ start: number; end: number }>;
        transcript: Array<Segment>;
        sharedBy?: string | null;
    };
    export type Segment = { start: number; end: number; text: string };
}

export const root = () => $V.api.endpoints.root;
const q = <T>(method: string, url: string, extra: object = {}) => $U.http.query<T>({ method, url, ...extra } as any);
const bg = <T>(url: string, params?: object) => q<T>("GET", url, { params, background: true });

export const collabApi = {
    status: () => bg<Collab.Status>("/collab/status"),
    overview: () => bg<Collab.Overview>("/collab/overview"),
    meetings: (view: string) => bg<Array<Collab.Meeting>>("/collab/meetings", { view }),
    createMeeting: (body: object) => q<Collab.Meeting>("POST", "/collab/meetings", { body }),
    cancelMeeting: (id: string, scope?: "one" | "all") => q<Collab.Meeting>("POST", `/collab/meetings/${id}/cancel${scope ? `?scope=${scope}` : ""}`),
    // PulseIQ briefs
    mailCatchUp: () => q<{ brief: Collab.InboxBrief; count: number; unread: number }>("POST", "/collab/mail/catchup", { background: true }),
    replyIdeas: (folder: string, uid: number) => bg<{ replies: Array<{ label: string; prompt: string }> }>("/collab/mail/replies", { folder, uid }),
    chatCatchUp: (id: string) =>
        q<{ brief: { summary: string; points?: Array<string>; forYou?: Array<string>; decisions?: Array<string> } | null; count: number; fresh: number }>(
            "POST",
            `/collab/chat/channels/${id}/catchup`,
            { background: true },
        ),
    meetingBrief: (id: string) => q<{ brief: Collab.MeetingBrief; sources: { notes: number; chat: number; emails: number } }>("POST", `/collab/meetings/${id}/brief`, { background: true }),
    meeting: (id: string) => bg<Collab.Meeting>(`/collab/meetings/${id}`),
    meetingByRoom: (room: string) => bg<Collab.Meeting & { found?: boolean; autoNotes?: boolean; notesTo?: string; notesLanguage?: string }>(`/collab/meetings/room/${encodeURIComponent(room)}`),
    notesSettings: (id: string, body: { autoNotes: boolean; notesTo: string; language: string; future: boolean }) =>
        q<{ ok: boolean; updated: number }>("PUT", `/collab/meetings/${id}/notes`, { body, background: true }),
    personCalendar: (personId: number, from: Date, to: Date) =>
        bg<Array<{ start: string; end: string; title: string; shared: boolean; meetingId?: string | null }>>(`/collab/calendar/people/${personId}`, {
            from: from.toISOString(),
            to: to.toISOString(),
        }),
    // find a time and availability polls
    findTime: (body: { attendees: Array<string>; minutes: number; days: number; from?: string; timeZone: string }) =>
        q<Collab.FindResult>("POST", "/collab/availability/find", { body, background: true }),
    workingHours: (timeZone: string) => bg<Collab.WorkingHours>("/collab/working-hours", { timeZone }),
    saveWorkingHours: (body: { timeZone: string; days: Array<number>; start: number; end: number }) =>
        q<Collab.WorkingHours>("PUT", "/collab/working-hours", { body }),
    polls: () => bg<Array<Collab.PollRow>>("/collab/polls"),
    poll: (id: string) => bg<Collab.Poll>(`/collab/polls/${id}`),
    createPoll: (body: { title: string; minutes: number; timeZone: string; attendees: Array<string>; slots: Array<string> }) =>
        q<Collab.Poll>("POST", "/collab/polls", { body }),
    votePoll: (id: string, answers: Record<string, string>) => q<Collab.Poll>("PUT", `/collab/polls/${id}/votes`, { body: { answers } }),
    pickPoll: (id: string, slotId: string) => q<Collab.Poll>("POST", `/collab/polls/${id}/pick`, { body: { slotId } }),
    closePoll: (id: string) => q<Collab.Poll>("POST", `/collab/polls/${id}/close`),
    respond: (id: string, response: string) =>
        q<Collab.Meeting>("POST", `/collab/meetings/${id}/respond`, { body: { response } }),
    calendar: (from: Date, to: Date) =>
        bg<{ mailbox?: string | null; events: Array<Collab.CalEvent> }>("/collab/calendar", {
            from: from.toISOString(),
            to: to.toISOString(),
        }),
    // mail
    mailbox: () =>
        bg<{ address?: string | null; name?: string; domain: string; canCreate: boolean }>("/collab/mail/mailbox"),
    createMailbox: (name?: string) =>
        q<{ address: string }>("POST", "/collab/mail/mailbox", { body: { name: name || null } }),
    folders: () => bg<{ address: string; folders: Array<Collab.Folder> }>("/collab/mail/folders"),
    messages: (folder: string, q_?: string, page = 0) =>
        bg<{ total: number; page: number; pageSize: number; items: Array<Collab.MessageRow> }>(
            "/collab/mail/messages",
            {
                folder,
                ...(q_ ? { q: q_ } : {}),
                page,
            },
        ),
    message: (folder: string, uid: number) => bg<Collab.Message>("/collab/mail/message", { folder, uid }),
    act: (folder: string, uids: Array<number>, action: string) =>
        q<{ ok: boolean }>("POST", "/collab/mail/act", { body: { folder, uids, action }, background: true }),
    send: (body: object) => q<{ ok: boolean; note?: string | null }>("POST", "/collab/mail/send", { body }),
    conversation: (folder: string, uid: number) => bg<{ subject: string; items: Array<Collab.Message> }>("/collab/mail/conversation", { folder, uid }),
    snoozes: () => bg<Array<{ messageId: string; until: string }>>("/collab/mail/snoozes"),
    draft: (body: object) => q<{ html: string }>("POST", "/collab/mail/draft", { body, background: true }),
    saveAttachment: (folder: string, uid: number, index: number) =>
        q<{ id: string; name: string }>(
            "POST",
            `/collab/mail/attachment/save?folder=${encodeURIComponent(folder)}&uid=${uid}&index=${index}`,
        ),
    updateMeeting: (id: string, body: object) => q<Collab.Meeting>("PUT", `/collab/meetings/${id}`, { body }),
    pin: (id: number) => q<Collab.ChatMessage>("POST", `/collab/chat/messages/${id}/pin`, { background: true }),
    pins: (id: string) => bg<Array<Collab.ChatMessage>>(`/collab/chat/channels/${id}/pins`),
    channelFiles: (id: string) =>
        bg<Array<{ messageId: number; author: string; createdAt: string; file: Collab.Link }>>(
            `/collab/chat/channels/${id}/files`,
        ),
    activity: () =>
        bg<
            Array<{
                kind: "mention" | "reply" | "reaction";
                at: string;
                channelId: string;
                where: string;
                message: Collab.ChatMessage;
                emoji?: string;
                by?: Array<string>;
            }>
        >("/collab/chat/activity"),
    threads: () =>
        bg<
            Array<{
                channelId: string;
                where: string;
                parent: Collab.ChatMessage;
                latest?: Array<Collab.ChatMessage> | null;
            }>
        >("/collab/chat/threads"),
    attachmentUrl: (folder: string, uid: number, index: number) =>
        `${root()}/collab/mail/attachment?folder=${encodeURIComponent(folder)}&uid=${uid}&index=${index}`,
    // chat
    people: () => bg<Array<Collab.Person>>("/collab/chat/people"),
    org: () => bg<Array<Collab.OrgMember>>("/collab/org"),
    /** AI agents for the guest picker; empty (canInvite false) when the caller may not invite them */
    guestAgents: (meetingId?: string) =>
        bg<{ canInvite: boolean; agents: Array<Collab.GuestAgent> }>("/collab/agents", meetingId ? { meetingId } : undefined),
    agentsJoin: (id: string) =>
        q<{ channelId?: string | null; joined: number; agents: Array<{ id: number; name: string; shortName: string }> }>(
            "POST",
            `/collab/meetings/${id}/agents/join`,
        ),
    agentsAsk: (id: string, body: string) =>
        q<{ ok: boolean; channelId: string; answered: Array<string> }>("POST", `/collab/meetings/${id}/agents/ask`, {
            body: { body },
        }),
    agents: () => bg<Array<Collab.Agent>>("/collab/chat/agents"),
    channels: () => bg<Array<Collab.Channel>>("/collab/chat/channels"),
    newChannel: (body: object) => q<{ id: string }>("POST", "/collab/chat/channels", { body }),
    direct: (people: Array<number>) => q<{ id: string }>("POST", "/collab/chat/direct", { body: { people } }),
    meetingThread: (meetingId: string) => q<{ id: string }>("POST", `/collab/chat/meeting/${meetingId}`),
    chat: (id: string, before?: number) =>
        bg<{
            channel: {
                id: string;
                kind: string;
                name?: string | null;
                topic?: string | null;
                private: boolean;
                meetingId?: string | null;
            };
            members: Array<{ id: number; name: string; image?: string | null }>;
            items: Array<Collab.ChatMessage>;
            more: boolean;
        }>(`/collab/chat/channels/${id}/messages`, before ? { before } : undefined),
    post: (id: string, body: string) =>
        q<Collab.ChatMessage>("POST", `/collab/chat/channels/${id}/messages`, { body: { body } }),
    thread: (id: number) =>
        bg<{ parent: Collab.ChatMessage; replies: Array<Collab.ChatMessage>; channelId: string }>(
            `/collab/chat/messages/${id}/thread`,
        ),
    postReply: (id: string, body: string, parentId: number) =>
        q<Collab.ChatMessage>("POST", `/collab/chat/channels/${id}/messages`, { body: { body, parentId } }),
    react: (id: number, emoji: string) =>
        q<Collab.ChatMessage>("POST", `/collab/chat/messages/${id}/reactions`, { body: { emoji }, background: true }),
    searchChat: (text: string) =>
        bg<Array<{ message: Collab.ChatMessage; channelId: string; channelKind: string; channelName: string }>>(
            "/collab/chat/search",
            { q: text },
        ),
    leave: (id: string) => q<{ ok: boolean }>("POST", `/collab/chat/channels/${id}/leave`),
    setTopic: (id: string, topic: string) =>
        q<{ ok: boolean }>("PUT", `/collab/chat/channels/${id}`, { body: { name: "", topic, members: [] } }),
    postFiles: async (id: string, files: Array<File>, body: string, parentId?: number) => {
        const form = new FormData();
        files.forEach((f) => form.append("files", f, f.name));
        form.append("body", body);
        if (parentId) form.append("parentId", String(parentId));
        const res = await fetch(`${root()}/collab/chat/channels/${id}/files`, {
            method: "POST",
            body: form,
            credentials: "include",
        });
        if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
        return (await res.json()) as Collab.ChatMessage;
    },
    fileUrl: (messageId: number, fileId: string, download = false) =>
        `${root()}/collab/chat/files/${messageId}/${fileId}${download ? "?download=true" : ""}`,
    /** data products for @mentions (cached for the session) */
    products: (() => {
        let cache: Promise<Array<Collab.Product>> | null = null;
        return () =>
            (cache ??= q<{ data: Array<any> }>("GET", "/products", { params: { limit: 500 }, background: true })
                .then((r) =>
                    (r?.data ?? []).map((p: any) => ({
                        id: String(p.id),
                        name: p.name,
                        kit: p.kit,
                        note: p.note,
                        symbol: p.symbol,
                        color: p.color,
                    })),
                )
                .catch(() => ((cache = null), [] as Array<Collab.Product>)));
    })(),
    read: (id: string) => q<{ ok: boolean }>("POST", `/collab/chat/channels/${id}/read`, { background: true }),
    // huddles
    huddleOf: (channelId: string) =>
        q<{ huddle: Collab.Huddle | null }>("GET", `/collab/chat/channels/${channelId}/huddle`, { background: true }),
    huddleStart: (channelId: string) => q<Collab.HuddleJoin>("POST", `/collab/chat/channels/${channelId}/huddle`),
    huddleGet: (id: string) => q<{ huddle: Collab.Huddle }>("GET", `/collab/chat/huddles/${id}`, { background: true }),
    huddleJoin: (id: string) => q<Collab.HuddleJoin>("POST", `/collab/chat/huddles/${id}/join`),
    huddlePresence: (id: string) =>
        q<{ ended: boolean; inCall?: boolean; huddle: Collab.Huddle }>("POST", `/collab/chat/huddles/${id}/presence`, { background: true }),
    huddleLeave: (id: string) => q<{ huddle: Collab.Huddle }>("POST", `/collab/chat/huddles/${id}/leave`, { background: true }),
    huddleNotes: (id: string, on: boolean) =>
        q<{ huddle: Collab.Huddle }>("POST", `/collab/chat/huddles/${id}/notes`, { body: { on } }),
    editMessage: (id: number, body: string) =>
        q<Collab.ChatMessage>("PUT", `/collab/chat/messages/${id}`, { body: { body } }),
    deleteMessage: (id: number) => q<Collab.ChatMessage>("DELETE", `/collab/chat/messages/${id}`),
    // recordings
    recordings: () => bg<Array<Collab.RecordingRow>>("/collab/recordings"),
    searchRecordings: (query: string) => q<Collab.RecordingSearch>("GET", "/collab/recordings/search", { params: { q: query } }),
    trims: (id: string) => q<Collab.TrimState>("GET", `/collab/recordings/${id}/trims`),
    addTrim: (id: string, start: number, end: number) =>
        q<Collab.TrimState>("POST", `/collab/recordings/${id}/trims`, { body: { start, end } }),
    undoTrim: (id: string) => q<Collab.TrimState>("POST", `/collab/recordings/${id}/trims/undo`),
    restoreTrims: (id: string) => q<Collab.TrimState>("POST", `/collab/recordings/${id}/trims/restore`),
    clipAudience: (id: string, channelId: string) =>
        q<Collab.ClipAudience>("GET", `/collab/recordings/${id}/clip-audience`, { params: { channelId } }),
    createClip: (id: string, body: { start: number; end: number; channelId: string; note?: string }) =>
        q<{ id: string; start: number; end: number }>("POST", `/collab/recordings/${id}/clips`, { body }),
    clip: (id: string) => q<Collab.Clip>("GET", `/collab/clips/${id}`, { background: true }),
    recording: (id: string) => bg<Collab.RecordingDetail>(`/collab/recordings/${id}`),
    thumbUrl: (id: string) => `${root()}/collab/recordings/${id}/thumb`,
    cameraUrl: (id: string) => `${root()}/collab/recordings/${id}/camera`,
    comment: (id: string, at: number, body?: string, emoji?: string) =>
        q<Array<Collab.Comment>>("POST", `/collab/recordings/${id}/comments`, {
            body: { at, body: body ?? null, emoji: emoji ?? null },
            background: true,
        }),
    deleteComment: (id: string, commentId: number) =>
        q<Array<Collab.Comment>>("DELETE", `/collab/recordings/${id}/comments/${commentId}`),
    viewed: (id: string, watched: number) =>
        q<{ ok: boolean }>("POST", `/collab/recordings/${id}/view`, { body: { watched }, background: true }),
    updateRecording: (id: string, body: { title?: string; visibility?: string }) =>
        q<Collab.Recording>("PUT", `/collab/recordings/${id}`, { body }),
    ask: (id: string, question: string) =>
        q<{ answer: string }>("POST", `/collab/recordings/${id}/ask`, { body: { question }, background: true }),
    videoUrl: (id: string) => `${root()}/collab/recordings/${id}/video`,
    retry: (id: string) => q<Collab.Recording>("POST", `/collab/recordings/${id}/retry`),
    deleteRecording: (id: string) => q<{ ok: boolean }>("DELETE", `/collab/recordings/${id}`),
    keys: () =>
        bg<Array<{ id: number; prefix: string; createdDate: string; lastUsedAt?: string | null }>>(
            "/collab/companion/keys",
        ),
    newKey: () => q<{ key: string }>("POST", "/collab/companion/keys"),
    revokeKey: (id: number) => q<{ ok: boolean }>("DELETE", `/collab/companion/keys/${id}`),
    upload: async (form: FormData) => {
        const res = await fetch(root() + "/collab/recordings", { method: "POST", body: form, credentials: "include" });
        if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
        return (await res.json()) as Collab.Recording;
    },
};

/** Live events: one connection for the whole CollabIQ page. */
let hub: HubConnection | null = null;
const handlers: Record<string, Set<(e: any) => void>> = {};
const connect = () => {
    if (hub) return hub;
    hub = new HubConnectionBuilder()
        .withUrl(root() + "/hubs/collab")
        .configureLogging(LogLevel.Warning)
        .withAutomaticReconnect()
        .build();
    for (const ev of ["collabMessage", "collabTyping", "collabPresence", "collabMail", "collabFollowUp", "collabStatus", "collabHuddle", "notification"])
        hub.on(ev, (e) => {
            handlers[ev]?.forEach((h) => h(e));
            m.redraw();
        });
    hub.start().catch(() => (hub = null));
    return hub;
};
export const collabLive = {
    /** new or changed chat messages */
    on: (f: (e: Collab.ChatEvent) => void) => collabLive.listen("collabMessage", f),
    listen: (event: "collabMessage" | "collabTyping" | "collabPresence" | "collabMail" | "collabFollowUp" | "collabStatus" | "collabHuddle" | "notification", f: (e: any) => void) => {
        (handlers[event] ??= new Set()).add(f);
        connect();
        return () => handlers[event]!.delete(f);
    },
    /** is the live connection up right now (the notification centre polls while it is not) */
    connected: () => hub?.state === "Connected",
    /** tell the conversation "…is typing" */
    typing: (channelId: string, parentId?: number) => {
        if (hub?.state == "Connected") hub.invoke("Typing", channelId, parentId ?? null).catch(() => {});
    },
};

// ---- formatting ----

export const pad = (n: number) => String(n).padStart(2, "0");
export const dayKey = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
export const clock = (d: Date) => d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
export const zone = () => Intl.DateTimeFormat().resolvedOptions().timeZone;
/** "14:05" today, "Tue" this week, "12 Nov" this year, else "12 Nov 2025" */
export const shortDate = (iso: string) => {
    const d = new Date(iso),
        now = new Date();
    if (dayKey(d) == dayKey(now)) return clock(d);
    if (now.getTime() - d.getTime() < 6 * 86400000 && d < now) return d.toLocaleDateString([], { weekday: "short" });
    return d.toLocaleDateString([], {
        day: "numeric",
        month: "short",
        ...(d.getFullYear() == now.getFullYear() ? {} : { year: "numeric" }),
    });
};
export const duration = (s: number) => {
    const h = Math.floor(s / 3600),
        mm = Math.floor((s % 3600) / 60),
        ss = Math.floor(s % 60);
    return h ? `${h}:${pad(mm)}:${pad(ss)}` : `${mm}:${pad(ss)}`;
};
/** An avatar's content: the picture when there is one (initials stay underneath if it fails to load), else the initials. */
export const face = (name?: string | null, image?: string | null): m.Children => [
    initials(name),
    image
        ? m("img", {
              src: image,
              alt: "",
              loading: "lazy",
              onerror: (e: Event) => ((e.target as HTMLElement).style.display = "none"),
          })
        : null,
];

export const initials = (name?: string | null) =>
    (name ?? "?")
        .replace(/\(AI agent\)\s*$/i, "")
        .split(/[\s@.]+/)
        .filter((w) => w && !/^[·()\-–—|]/.test(w))
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("");
/** a stable hue per person, for avatars */
export const hue = (s: string) => [...s].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7);

export const copyText = async (text: string, message: string) => {
    try {
        await navigator.clipboard.writeText(text);
        $U.toast.open({ type: "success", message });
    } catch {
        $U.toast.open({ type: "error", message: text });
    }
};
