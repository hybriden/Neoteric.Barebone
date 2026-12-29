# Neoteric.Barebone.Graph

This package lets a CMS 13 site answer Optimizely Graph queries itself. You get the same endpoint and schema as with the Graph service,
and the answers come from the content in your own CMS.

Use it to develop without an account or an internet connection, or to test against content you control. It also suits a site whose
content has to stay on your own servers. To move to the service, change the gateway address and the keys. Your queries stay the same.

You can install it without the other Barebone packages, and none of them install this one.

**This is a preview.** We tested it with Optimizely's own packages, SDKs and the CMS 13.8 interface, but have not compared its answers with
the Graph service itself. Try your queries against the service before you go live there.

## Install

```bash
dotnet add package Neoteric.Barebone.Graph --prerelease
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

`GatewayAddress` is the address of your site, without a path. You make up the keys yourself. With the single key, a caller
can read what anonymous visitors can see. With the secret, a caller can read all content, drafts included, so keep it on the server. If
you leave the keys out, the site does not start.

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

To come back, change the settings again. You don't have to synchronize anything, because the package reads the content from the CMS.

If you have a front end on another server, give it the new address and the new single key too.

## What works

- **Queries:** filters, sorting, facets, cursors, full-text search with stemming, phrases, fuzzy matches and highlighting, synonyms,
  pinned results, fragments, variables and introspection
- **Content:** pages, blocks, media, Visual Builder experiences, content areas, rich text, links, languages and versions
- **Clients:** Optimizely's `IGraphClient` and JavaScript SDK, or anything that can send GraphQL
- **The CMS:** previews of drafts, Content Manager, GraphiQL, Smooth Rebuild and the synchronization job
- **Access:** the single key, the app key and secret, signed requests and preview tokens. Access rights apply to blocks inside a page as well.
- **Webhooks:** the same addresses and messages

You see a change in the next answer, with no wait for an index to catch up. If your site runs on several servers, the package uses the
CMS events to tell the others, and is built to have them up to date about a second later. We have not tested that with two real servers.

### What differs from the service

We compared the documents with what Optimizely's own packages send to Graph, and tested with their SDKs and the CMS 13.8 interface.
We have not run it side by side with a live Graph account, so try your own queries against both before you switch a live site. We know of
these differences:

- We rank results by the same idea, but with other scores. Two results that match about equally well can change places.
- `_ranking: SEMANTIC` sorts by relevance, without a language model.
- We know the word forms of English, Norwegian, Swedish and Danish. In other languages, a search matches whole words.
- You can't search content from other systems. If one sends its content, the site accepts it, logs a warning and throws it away.
- If callers may not see a block, they get the page without it. The same goes for drafts, and for blocks in rich text.
- If callers may not see a page, they can still see its address in links to it.
- You get no webhook when a page expires, although the page does disappear from the answers.
- Synonyms, pinned results and webhooks stay in the Graph you made them in. Make them again when you switch.
- If you map data with your own `IPropertyMapper`, you get it back the way the CMS stores it.
- `EnableNullability` doesn't change the schema, so a field you require in the CMS can still be null in it.

### Keeping a page out

To keep a page out, remove read access for the role `SearchIndexer`, as you would with the service. A database that started out on CMS 12
doesn't have that role. This package then includes all pages and says so in the log. The service needs you to give the role access first.

### Signed requests

A signed request (HMAC) is valid for five minutes before and after the time in its signature. The package doesn't remember which ones it
has seen, so someone who gets hold of one can send that same request again until the time is up. They can't change it. Use HTTPS, so that
others can't read your requests on the way.

### Limits

Anyone with the single key can send a query, so the package refuses those that ask for more than this:

| | At most |
|---|---|
| Size of an answer | 32 MB, or 250,000 objects |
| Searches in one query | 100, and 10,000 through `_link` and `_children` |
| Facets in one search | 100 |
| Ranges in one facet | 1,000 |
| Conditions in one query | 5,000 |
| Words to search for in one query | 5,000, or 100 with `fuzzy` |
| Length of one text to search for | 20,000 characters |
| Length of a `like` pattern | 1,000 characters |
| Nesting | 200 levels, with fragments written out |
| Blocks inside blocks, with fragments that contain themselves | 10 levels |
| Lists inside lists in the type of a variable | 5 levels |
| Time | 15 seconds, when the caller has the single key |

## Performance

The package keeps all published content in memory and answers from there. We measured this on a PC with 24 threads and a site with
9,500 pages:

| Query | Median | Under load |
|---|---|---|
| One page, by its address | 0.3 ms | 17,000 a second |
| Full-text search with facets | 4 ms | 12,000 a second |
| A sorted list | 7 ms | 15,000 a second |
| A query you have asked before | 0.1 ms | 21,000 a second |

After we published a page, the first answer took 28 ms. After a restart it took about 6 seconds, a number from shortly before the last
changes to the package. The site used 290 MB of memory with empty CMS caches, and 470 MB with full ones. If you have hundreds of
thousands of pages, use the service.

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
