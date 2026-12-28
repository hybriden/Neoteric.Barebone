import { editable } from "neoteric-barebone-react";
import { type ReactNode, useState } from "react";
import type { MenuItem, PageProps, Site, StartPage } from "../content";
import { classNames } from "./Area";

type Props = PageProps<Pick<StartPage, "hideSiteHeader" | "hideSiteFooter" | "ope">> & {
    children: ReactNode;
};

/** The header and the footer, around what is on the page. */
export function Layout({ context, hideSiteHeader, hideSiteFooter, ope, children }: Props) {
    return (
        <>
            {context?.readOnlyMessage && (
                <div className="container alert text-center" role="alert">
                    {context.readOnlyMessage}
                </div>
            )}
            {context && !hideSiteHeader && <Header site={context} ope={ope} />}
            <div className="container">{children}</div>
            {context && !hideSiteFooter && <Footer site={context} ope={ope} />}
        </>
    );
}

/** The menu of this part of the site, beside what is on the page. */
export function WithSubMenu({ context, children }: Pick<Props, "context" | "children">) {
    return (
        <>
            <Breadcrumbs context={context} />
            <div className="row">
                <div className="d-none d-lg-flex col-3 aside">
                    <SubMenu items={context?.subMenu ?? []} className="mb-auto" />
                </div>
                <div className="col-12 col-lg-9">{children}</div>
            </div>
        </>
    );
}

export function Breadcrumbs({ context }: Pick<Props, "context">) {
    return (
        <nav aria-label="breadcrumb">
            <ol className="breadcrumb d-none d-lg-flex">
                {context?.breadcrumbs.map(({ name, url }, index, { length }) =>
                    url ? (
                        <li key={index} className="breadcrumb-item">
                            <a href={url}>{name}</a>
                        </li>
                    ) : (
                        <li
                            key={index}
                            className="breadcrumb-item active"
                            aria-current={index === length - 1 ? "page" : undefined}
                        >
                            {name}
                        </li>
                    ),
                )}
            </ol>
        </nav>
    );
}

function Header({ site, ope }: { site: Site; ope: Props["ope"] }) {
    const [open, setOpen] = useState(false);
    return (
        <header>
            <div className="container">
                <nav className="navbar navbar-expand-lg">
                    <div className="container-fluid">
                        <a
                            className="navbar-brand logo"
                            href={site.homeUrl}
                            title={site.logotypeTitle}
                        >
                            <div {...editable(ope, "SiteLogotype")}>
                                <img src={site.logotype ?? undefined} alt={site.logotypeTitle} />
                            </div>
                        </a>
                        <button
                            className="navbar-toggler"
                            type="button"
                            aria-controls="navbarNav"
                            aria-expanded={open}
                            aria-label="Toggle navigation"
                            onClick={() => setOpen(!open)}
                        >
                            <span className="navbar-toggler-icon" />
                        </button>
                        <div
                            className={classNames("collapse navbar-collapse", open && "show")}
                            id="navbarNav"
                        >
                            <ul className="navbar-nav">
                                {site.menu.map((item, index) => (
                                    <li key={index} className="nav-item">
                                        <a
                                            className={classNames(
                                                "nav-link",
                                                item.selected && "active",
                                            )}
                                            href={item.url}
                                            target={item.target ?? undefined}
                                        >
                                            {item.name}
                                        </a>
                                    </li>
                                ))}
                            </ul>
                        </div>
                    </div>
                </nav>
            </div>
        </header>
    );
}

function SubMenu({ items, className }: { items: MenuItem[]; className?: string }) {
    return (
        <ul className={classNames("nav nav-pills flex-column", className)}>
            {items.map((item, index) => (
                <li key={index} className="nav-item">
                    <a
                        href={item.url}
                        target={item.target ?? undefined}
                        className={classNames("nav-link", item.selected && "active")}
                    >
                        {item.name}
                    </a>
                    {item.children.length > 0 && <SubMenu items={item.children} />}
                </li>
            ))}
        </ul>
    );
}

function Footer({ site, ope }: { site: Site; ope: Props["ope"] }) {
    return (
        <footer>
            <div className="container">
                <div className="row">
                    {site.footer.map(({ heading, property, links }, index) => (
                        <div key={property} className="col-3">
                            <h3>{heading}</h3>
                            <ul {...editable(ope, property)}>
                                {links.map((link, position) => (
                                    <li key={position}>
                                        <a
                                            href={link.href}
                                            title={link.title ?? undefined}
                                            target={link.target ?? undefined}
                                        >
                                            {link.text}
                                        </a>
                                    </li>
                                ))}
                            </ul>
                            {site.user && index === site.footer.length - 1 && (
                                <ul>
                                    <li>
                                        <a href={site.user.url}>{site.user.text}</a>
                                    </li>
                                </ul>
                            )}
                        </div>
                    ))}
                </div>
            </div>
        </footer>
    );
}
