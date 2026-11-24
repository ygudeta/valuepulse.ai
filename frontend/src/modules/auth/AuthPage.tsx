import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { AppLogo } from "@elements/AppLogo";
import { PageCommons } from "@elements/PageCommons";
import { SystemPrivacy } from "@modules/system/SystemPrivacy";

const goTo = (target: keyof typeof $V.api.auth) => () =>
    (window.location.href = $V.api.endpoints.root + $V.api.auth[target]);

export const AuthPage: m.Component = {
    view: () => (
        <div class="AuthPage">
            <a data-brand href={$V.routes.public}>
                {m(AppLogo, { size: 3.5 })}
                <b>
                    <strong>{$L.l000[0]}</strong>
                    <span>{$L.l000[1]}</span>
                    <small>{$L.l000[2]}</small>
                </b>
            </a>
            <div data-providers>
                <h4>{$L.l685}</h4>
                {/** Microsoft */}
                <button class="vp:btn" onclick={goTo("microsoft")}>
                    <i class="vp:i-[logos--microsoft-icon]"></i>
                    <b>
                        {$L.l692} {$L.l688}
                    </b>
                    <i class="vp:i-[mdi--arrow-right]"></i>
                </button>
                {/** Google */}
                <button class="vp:btn" onclick={goTo("google")}>
                    <i class="vp:i-[logos--google-icon] vp:text-lg"></i>
                    <b>
                        {$L.l692} {$L.l687}
                    </b>
                    <i class="vp:i-[mdi--arrow-right]"></i>
                </button>
                {/** Github */}
                {/* <button class="vp:btn" onclick={goTo("github")}>
                    <i class="vp:i-[logos--github-icon] vp:text-lg"></i>
                    <b>
                        {$L.l692} {$L.l686}
                    </b>
                    <i class="vp:i-[mdi--arrow-right]"></i>
                </button> */}
                {/** Apple */}
                {/* <button class="vp:btn" onclick={goTo("apple")}>
                    <i class="vp:i-[mdi--apple]"></i>
                    <b>{$L.l692} {$L.l689}</b>
                    <i class="vp:i-[mdi--arrow-right]"></i>
                </button> */}
            </div>
            <div data-footer>
                <button class="vp:btn vp:btn-link" onclick={() => $U.dialog.open(SystemPrivacy)}>
                    {$L.l690}
                </button>
                <span>
                    © {new Date().getFullYear()} {$L.l002}. {$L.l691}
                </span>
            </div>
            {m(PageCommons)}
        </div>
    ),
};
