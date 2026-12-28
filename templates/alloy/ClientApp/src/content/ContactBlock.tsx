import { editable } from "neoteric-barebone-react";
import type { ContactBlock as Props } from "../content";

export function ContactBlock({ image, heading, contact, linkUrl, linkText, ope }: Props) {
    return (
        <div className="contact">
            {image && <img src={image} alt="" {...editable(ope, "Image")} />}
            <h3 {...editable(ope, "Heading")}>{heading}</h3>
            <div {...editable(ope, "ContactPageLink")}>
                {contact && (
                    <p>
                        {contact.name}
                        <br />
                        {contact.phoneLabel}: {contact.phone}
                        <br />
                        {contact.emailLabel}:{" "}
                        {contact.email && <a href={`mailto:${contact.email}`}>{contact.email}</a>}
                    </p>
                )}
            </div>
            {linkUrl && (
                <a
                    href={linkUrl}
                    title={linkText ?? undefined}
                    className="btn-blue"
                    {...editable(ope, "LinkText")}
                >
                    {linkText}
                </a>
            )}
        </div>
    );
}
