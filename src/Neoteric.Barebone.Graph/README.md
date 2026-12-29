# Neoteric.Barebone.Graph

Optimizely Graph for CMS 13, answered by the CMS itself. Your site gets the endpoint, the schema and the keys it would have had with
the Graph service, but the answers come from the content in your own CMS.

Use it to develop without an account or an internet connection, to run tests against content you control, or to host a site where the
content may not leave the building. When you want the service, change one setting. Your queries stay the same.

It works on its own. You don't need the other Barebone packages, and none of them install this one.

## Install

```bash
dotnet add package Neoteric.Barebone.Graph
```

```csharp
services.AddBareboneGraph();
```

Leave the call to Optimizely's `AddContentGraph` as it is. The conventions you give it, for types to leave out and fields to add, apply
here too.

```json
"Optimizely": {
  "ContentGraph": {
    "GatewayAddress": "https://localhost:5000",
    "AppKey": "my-site",
    "Secret": "<any random bytes, in base64>",
    "SingleKey": "<any random text>"
  }
}
```

`GatewayAddress` is the address of your site, without a path. You make up the keys yourself. The single key only gives access to what
everyone may see. The secret gives access to everything, drafts included, so keep it on the server. Without keys, nobody gets in.

Now you can query `https://localhost:5000/content/v2`:

```graphql
{
  ArticlePage(where: { _fulltext: { match: "bears" } }, orderBy: { _ranking: RELEVANCE }, limit: 10) {
    total
    items { Heading _metadata { url { default } } }
  }
}
```

## Switch to the service, and back

Set `GatewayAddress` to `https://cg.optimizely.com`, use the keys Optimizely gave you, and run the scheduled job that sends your
content to Graph. You can leave `AddBareboneGraph` where it is: while the gateway is at `optimizely.com`, the package does nothing.

To come back, change the settings again. There is nothing to synchronize, because the content is read from the CMS.

A front end on another server needs the same change: the new address and the new single key.

## What works

- **Queries:** filters, sorting, facets, cursors, full-text search with stemming, phrases, fuzzy matches and highlighting, synonyms,
  pinned results, fragments, variables and introspection
- **Content:** pages, blocks, media, Visual Builder experiences, content areas, rich text, links, languages and versions
- **Clients:** Optimizely's `IGraphClient` and JavaScript SDK, or anything that can send GraphQL
- **The CMS:** previews of drafts, Content Manager, GraphiQL, Smooth Rebuild and the synchronization job
- **Access:** the single key, the app key and secret, signed requests and preview tokens. Access rights apply to blocks inside a page as well.
- **Webhooks:** the same addresses and messages

A change shows in the next answer, so there is no delay while an index catches up. On a site with several servers, the others follow a
second later, as long as the CMS events reach them.

### What differs from the service

We compared the documents with what Optimizely's own packages send to Graph, and tested with their SDKs and the CMS 13.8 interface.
We have not run it side by side with a live Graph account. These are the differences we know of:

- Ranking follows the same idea, but the scores are not the same numbers, so results that are almost equally good can change places.
- `_ranking: SEMANTIC` sorts by relevance. There is no language model behind it.
- Word forms are known for English, Norwegian, Swedish and Danish. Other languages match whole words.
- Content from other systems is not included. If something sends it, the site accepts it, writes a warning in the log and doesn't keep it.
- A block the caller may not see is left out of the page around it, also when it is a draft. That goes for blocks in rich text too.
- A link still shows the address of the page it points to, also when the caller may not see that page.
- There is no webhook when a page expires, although the page does disappear from the answers.
- Synonyms, pinned results and webhooks belong to the Graph they were made in. Make them again when you switch.
- Data that you map yourself with an `IPropertyMapper` comes out the way it is stored.
- `EnableNullability` doesn't change the schema, so a field that is required in the CMS can still be null in it.

### Keeping a page out

As with the service, a page is left out when the role `SearchIndexer` has no read access to it. Databases that were made by CMS 12 don't
have that role. This package then includes everything and says so in the log, but the service needs you to give the role access first.

### Limits

Anyone with the single key can send a query, so a query that would keep the server busy gets an error instead. The limits are far above
what a site needs:

| | At most |
|---|---|
| Size of an answer | 32 MB, or 250,000 objects |
| Searches in one query | 100, and 10,000 through `_link` and `_children` |
| Facets in one search | 100 |
| Conditions in one query | 5,000 |
| Words to search for in one query | 5,000, or 100 with `fuzzy` |
| Nesting | 200 levels, with fragments written out |
| Time | 15 seconds, when the caller has the single key |

## Performance

Everything published is kept in memory, and a query reads from there. On a PC with 24 threads and a site with 9,500 pages:

| Query | Median | Under load |
|---|---|---|
| One page, by its address | 0.3 ms | 17,000 a second |
| Full-text search with facets | 4 ms | 12,000 a second |
| A sorted list | 7 ms | 15,000 a second |
| A query that was asked before | 0.1 ms | 21,000 a second |

The first answer after a start took 6 seconds, and the first one after a page was published 28 ms. The site used 290 MB of memory
when the caches of the CMS were empty, and 470 MB when they were full. A site with hundreds of thousands of pages is better off with
the service.

## Options

If you already use the conventions of `AddContentGraph`, stay with those. They work with both. Without them:

```csharp
services.AddBareboneGraph(options => options
    .Exclude<SettingsPage>()
    .AddField<ArticlePage, int>("ReadingTime", page => page.WordCount / 200));
```

| Option | Default | |
|---|---|---|
| `Exclude<T>()` | | Keeps a content type out, and those that inherit from it |
| `AddField<T, TValue>()` | | Adds a field that you work out from the content |
| `ContentVersionSynchronizationMode` | `All` | `PublishedOnly` or `DraftAndPublishedOnly` keep fewer versions |
| `MaxVersionsInMemory` | 50,000 | Drafts and old versions beyond this are read from the database when an editor searches |
| `AllowAnyOrigin` | On | Lets browsers on other sites ask |
| `MaxRequestSize` | 1 MB | |
| `AnswerInProcess` | On | Optimizely's packages on the site get their answers without a call over the network |

To search in PDF files, register an `IMediaTextReader` that gets the text out of them. Text, HTML and Office files work without.

To ask from code on the site itself, use `IBareboneGraph`:

```csharp
using var answer = await graph.QueryAsync("{ ArticlePage { total } }");
```

It sees what an anonymous visitor sees. It keeps working when the site uses the service, but still answers from the CMS.

## When something is wrong

- **The site does not start, and says "Invalid credentials":** a key is missing in the settings, or `Secret` is not base64.
- **The site tries to call itself while it starts:** `GatewayAddress` has a path. Optimizely's packages ignore it, so leave it out.
- **A query is refused:** the answer says why. Set the log level of `Neoteric.Barebone.Graph` to `Debug` to see refused queries in the log.
- **`/api/webhooks`, `/api/pinned/collections` or `/resources/synonyms` gives 404:** the app key or secret is wrong. Without the right
  ones, the request goes on to your site, which may have pages of its own there.
- **`/Optimizely/Graph/Proxy/Query` fails with "Cannot access a closed Stream":** that is a fault in Optimizely's package (13.8), and
  the same happens with other gateways. Query `/content/v2` instead.

## Licence

[MIT](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/LICENSE). Made by [Hans Christian Thjømøe](https://github.com/hybriden) at Neoteric.
