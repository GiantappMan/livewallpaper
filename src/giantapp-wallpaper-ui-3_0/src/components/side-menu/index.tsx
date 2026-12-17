"use client";

import { useState } from "react";
import NavMenuItem from "./nav-menu-item";
import { ArrowDownTrayIcon, Cog6ToothIcon, GlobeAltIcon, InformationCircleIcon, Squares2X2Icon } from "@heroicons/react/24/outline";
import {
    Cog6ToothIcon as solidCogIcon,
    GlobeAltIcon as solidGlobeIcon,
    Squares2X2Icon as solidSquares2X2Icon,
    ArrowDownTrayIcon as solidArrowDownTrayIcon,
    InformationCircleIcon as solidInfoIcon
} from "@heroicons/react/24/solid";
import { usePathname } from "next/navigation";
import { useAtomValue } from "jotai";
import { langDictAtom } from "@/atoms/lang";
import { useDownloadStatus } from "@/hooks/use-download-status";

export default function SideMenu({ lang }: { lang: string }) {
    const dictionary = useAtomValue(langDictAtom);
    const { activeItems } = useDownloadStatus(1500);
    const [sidebarTopNavigation] = useState([
        {
            name: dictionary['common'].local,
            href: `/${lang}`,
            urls: [`/${lang}`, `/${lang}.html`],
            icon: Squares2X2Icon,
            selectedIcon: solidSquares2X2Icon,
            current: false,
        },
        {
            name: dictionary['common'].hub,
            href: `/${lang}/hub`,
            urls: [`/${lang}/hub`, `/${lang}/hub.html`],
            icon: GlobeAltIcon,
            selectedIcon: solidGlobeIcon,
            current: false,
        },
        {
            name: dictionary['common'].downloads,
            href: `/${lang}/downloads`,
            urls: [`/${lang}/downloads`, `/${lang}/downloads.html`],
            icon: ArrowDownTrayIcon,
            selectedIcon: solidArrowDownTrayIcon,
            current: false,
        },
    ]);

    const [sidebarBottomNavigation] = useState([
        {
            name: dictionary['common'].settings,
            href: `/${lang}/settings`,
            urls: [`/${lang}/settings`, `/${lang}/settings.html`],
            icon: Cog6ToothIcon,
            selectedIcon: solidCogIcon,
            current: false,
        },
        {
            name: dictionary['common'].about,
            href: `/${lang}/about`,
            urls: [`/${lang}/about`, `/${lang}/about.html`],
            icon: InformationCircleIcon,
            selectedIcon: solidInfoIcon,
            current: false,
        },
    ]);
    const pathname = usePathname();
    //更新current
    sidebarTopNavigation.forEach((item) => {
        item.current = item.urls.includes(pathname)
        // console.log("test", item.urls, pathname, item.current);
    });

    sidebarBottomNavigation.forEach((item) => {
        item.current = item.urls.includes(pathname)
        if (item.href === `/${lang}/settings`) {
            item.current = pathname.startsWith(`/${lang}/settings`) || item.urls.includes(pathname)
        }
    });

    return (
        <>
            <div className="flex w-[72px] shrink-0 overflow-y-auto overflow-x-clip border-e border-border/60 dark:border-white/[0.08] bg-background/95 dark:bg-[#09090b] py-4">
                <div className="flex flex-1 w-full flex-col items-center justify-between">
                    <div className="flex flex-col items-center gap-3">
                        {sidebarTopNavigation.map((item) => (
                            <NavMenuItem
                                key={item.name}
                                href={item.href}
                                name={item.name}
                                icon={item.icon}
                                selectedIcon={item.icon}
                                current={item.current}
                                badge={item.name === dictionary['common'].downloads ? activeItems.length : undefined}
                            />
                        ))}
                    </div>
                    <div className="flex flex-col items-center gap-3">
                        {sidebarBottomNavigation.map((item) => (
                            <NavMenuItem
                                key={item.name}
                                href={item.href}
                                name={item.name}
                                icon={item.icon}
                                selectedIcon={item.icon}
                                current={item.current}
                            />
                        ))}
                    </div>
                </div>
            </div>
        </>
    );
}