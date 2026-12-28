import { Fragment } from "react";
import type { BlockPreview as Props } from "../content";
import { Area } from "../parts/Area";

/** What an editor sees when they open a block: the block in each of its widths. */
export function BlockPreview({ headings, blocks }: Props) {
    return (
        <div className="container pt-2">
            {blocks.map((block, index) => (
                <Fragment key={index}>
                    <p className="alert alert-info mt-3">{headings[index]}</p>
                    <div className="row">
                        <Area items={[block]} />
                    </div>
                </Fragment>
            ))}
        </div>
    );
}
