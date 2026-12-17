"use client";

import { useEffect, useState, use } from "react";
import { Skeleton } from "@/components/ui/skeleton"
import { Locale } from "@/i18n-config";


//next 15 起 params 为 Promise，客户端组件用 React.use() 解包；校验器约束 lang 为 string，运行时必为 Locale
const Page = ({ params }: {
    params: Promise<{ lang: string }>;
}) => {
    const { lang: rawLang } = use(params);
    const lang = rawLang as Locale;
    const [loading, setLoading] = useState(true);
    const [iframeSrc, setIframeSrc] = useState<string | undefined | null>();

    useEffect(() => {
        const tmpParams = new URLSearchParams(window.location.search);
        const target = tmpParams.get('target') as string | null;
        if (target) {
            setIframeSrc(target);
        }
        else {
            const defaultMode = localStorage.getItem("theme") || "system";
            // const url = `${process.env.NEXT_PUBLIC_HUB_Address}/${lang}/hub?mode=${defaultMode}&nh=1`;
            const url = `${process.env.NEXT_PUBLIC_HUB_Address}/${lang}/explorer?mode=${defaultMode}`;
            setIframeSrc(url);
        }
    }, [lang]);

    return (
        <>

            {/*hub 页在应用布局的内容卡内：TitleBar 占 2.75rem（44px），可用高度 = 100vh - 2.75rem*/}
            <div className="w-full h-[calc(100vh-2.75rem)]">
                {loading &&
                    <div className="grid grid-cols-4 xl:grid-cols-5 2xl:grid-cols-6 gap-4 p-4 overflow-y-auto h-full pb-20">
                        {
                            Array.from({ length: 12 }).map((_, i) => (
                                <div className="flex flex-col space-y-3" key={i}>
                                    <Skeleton className="h-[180px]  rounded-xl" />
                                    <div className="space-y-2">
                                        <Skeleton className="h-4 w-4/5" />
                                        <Skeleton className="h-4 w-3/5" />
                                    </div>
                                </div>
                            ))}
                    </div>}

                {iframeSrc && <iframe
                    allowFullScreen={true}
                    className={`w-full h-full ${loading ? 'hidden' : 'block'}`}
                    src={iframeSrc}
                    onLoad={() => setLoading(false)}
                />}
            </div>
        </>
    );
};

export default Page;
