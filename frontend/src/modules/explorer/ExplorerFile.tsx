import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ExplorerFile {
    query: VPTypeExplorer.Query;
    isActive?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

const sampleRepeat = 7,
    sampleFiles = [
        {
            id: "1",
            name: "root-folder",
            flag: "folder",
            size: 4096,
            created: "2025-01-01T10:00:00Z",
            modified: "2025-10-01T12:00:00Z",
        },
        {
            id: "2",
            name: "documents",
            flag: "folder",
            size: 2048,
            created: "2025-01-05T09:30:00Z",
            modified: "2025-09-20T08:45:00Z",
        },
        {
            id: "3",
            name: "resume.docx",
            flag: "file",
            size: 56000,
            created: "2025-01-10T11:00:00Z",
            modified: "2025-09-15T14:00:00Z",
        },
        {
            id: "4",
            name: "coverletter.pdf",
            flag: "file",
            size: 45000,
            created: "2025-01-12T15:00:00Z",
            modified: "2025-09-18T16:30:00Z",
        },
        {
            id: "5",
            name: "photos",
            flag: "folder",
            size: 10240,
            created: "2025-01-07T10:30:00Z",
            modified: "2025-09-25T17:20:00Z",
        },
        {
            id: "6",
            name: "vacation",
            flag: "folder",
            size: 5120,
            created: "2025-01-15T12:00:00Z",
            modified: "2025-09-22T11:30:00Z",
        },
        {
            id: "7",
            name: "beach.png",
            flag: "file",
            size: 1800000,
            created: "2025-01-20T08:00:00Z",
            modified: "2025-09-23T14:40:00Z",
        },
        {
            id: "8",
            name: "notes.txt",
            flag: "file",
            size: 1234,
            created: "2025-01-03T07:45:00Z",
            modified: "2025-09-19T09:50:00Z",
        },
        {
            id: "9",
            name: "shortcut.link",
            flag: "link",
            size: 0,
            created: "2025-01-25T13:00:00Z",
            modified: "2025-09-30T10:00:00Z",
        },
    ];

export const ExplorerFile: m.ClosureComponent<ExplorerFile> = () => {
    return {
        view: ({ attrs: { isActive } }) => {
            return (
                <div class="ExplorerFile" data-workbench-active={isActive}>
                    <div class="vp:sh-container-lg">
                        <div class="vp:sh-page-header">
                            <div class="vp:breadcrumbs vp:text-base vp:font-stretch-ultra-condensed vp:[&_i]:text-sm">
                                <ul>
                                    <li>
                                        <span>
                                            <i class="vp:i-[hugeicons--folder-01]" />
                                            Home
                                        </span>
                                    </li>
                                    <li>
                                        <span>
                                            <i class="vp:i-[hugeicons--folder-01]" />
                                            Valuepulse
                                        </span>
                                    </li>
                                    <li>
                                        <span>
                                            <i class="vp:i-[hugeicons--folder-02]" />
                                            Imports
                                        </span>
                                    </li>
                                </ul>
                            </div>
                            <small class="vp:flex vp:gap-1 vp:opacity-60">
                                <b>{sampleFiles.length * sampleRepeat}</b>
                                {$L.l246}
                            </small>
                            <div class="vp:flex vp:gap-2">
                                {/** Search */}
                                <label class="ListSearch vp:join-item vp:input vp:input-sm">
                                    <i class="vp:i-[hugeicons--search-02]" />
                                    <input type="text" placeholder={$L.l097} />
                                </label>
                                <div class="vp:join">
                                    {/** Sort */}
                                    {m(FloatingPopper, {
                                        options: { trigger: "hover" },
                                        anchor: (
                                            <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm">
                                                <i class="vp:i-[hugeicons--sorting-04]" />
                                            </button>
                                        ),
                                        content: (
                                            <ul class="vp:sh-menu vp:text-smx">
                                                <li data-menu-title>{$L.l420}</li>
                                                {/** Name */}
                                                <li>
                                                    <button>{$L.l064}</button>
                                                </li>
                                                {/** Created */}
                                                <li>
                                                    <button>{$L.l089}</button>
                                                </li>
                                                {/** Modified */}
                                                <li>
                                                    <button data-menu-active>{$L.l421}</button>
                                                </li>
                                                {/** Type */}
                                                <li>
                                                    <button>{$L.l085}</button>
                                                </li>
                                                {/** Size */}
                                                <li>
                                                    <button>{$L.l244}</button>
                                                </li>
                                            </ul>
                                        ),
                                    })}
                                    {/** View */}
                                    {m(FloatingPopper, {
                                        options: { trigger: "hover" },
                                        anchor: (
                                            <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm">
                                                <i class="vp:i-[hugeicons--menu-square]" />
                                            </button>
                                        ),
                                        content: (
                                            <ul class="vp:sh-menu vp:text-smx">
                                                <li data-menu-title>{$L.l055}</li>
                                                {/** List */}
                                                <li>
                                                    <button>{$L.l312}</button>
                                                </li>
                                                {/** Tiles */}
                                                <li>
                                                    <button data-menu-active>{$L.l422}</button>
                                                </li>
                                            </ul>
                                        ),
                                    })}
                                </div>
                            </div>
                        </div>
                        <ul data-files-list>
                            {Array(sampleRepeat)
                                .fill(sampleFiles)
                                .flat()
                                .map(({ name, flag, size, modified }) => {
                                    const extension = (name.slice(((name.lastIndexOf(".") - 1) >>> 0) + 2) || "")
                                            .toLowerCase()
                                            .trim(),
                                        isFolder = flag == "folder",
                                        isLink = flag == "link";
                                    return (
                                        <li
                                            style={`--color:var(${
                                                isFolder
                                                    ? $A.colors.files.folder
                                                    : isLink
                                                      ? $A.colors.files.link
                                                      : $A.safe.color("files", extension, $A.colors.files.file)
                                            })`}
                                        >
                                            <div data-file-top>
                                                <i
                                                    class={
                                                        isFolder
                                                            ? $A.icons.files.folder
                                                            : isLink
                                                              ? $A.icons.files.link
                                                              : $A.safe.icon("files", extension, $A.icons.files.file)
                                                    }
                                                />
                                                <button class="vp:btn vp:btn-square vp:text-base vp:btn-sm">
                                                    <i class={$A.icons.ui.dotsThree} />
                                                </button>
                                            </div>
                                            <div data-file-middle>
                                                <b>{name}</b>
                                                <span>{Math.round(size / 1000)} mb</span>
                                                <small>{$U.date.local(modified)}</small>
                                            </div>
                                        </li>
                                    );
                                })}
                        </ul>
                    </div>
                </div>
            );
        },
    };
};
