import type { ContactTeaserProps } from "../content";

export function ContactTeaser({ name, text, image, email, phone }: ContactTeaserProps) {
    return (
        <div className="contact">
            <img className="mb-3" src={image ?? undefined} alt="" />
            <h2>{name}</h2>
            <p>{text}</p>
            <p>
                {email && (
                    <a className="d-block" href={`mailto:${email}`}>
                        {email}
                    </a>
                )}{" "}
                {phone && (
                    <a className="d-block" href={`tel:${phone}`}>
                        {phone}
                    </a>
                )}
            </p>
        </div>
    );
}
