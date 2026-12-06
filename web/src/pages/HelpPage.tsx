import { Card } from '@/components/ui'

/** Help (header). M0 keeps it short: what Planning is, the shared account, and AI assistants. */
export function HelpPage() {
  return (
    <main className="mx-auto w-full max-w-[760px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <h1 className="m-0 text-[30px] font-bold">Help</h1>
      <Card className="mt-6 p-6">
        <h2 className="m-0 text-[17px] font-semibold">One account, two products</h2>
        <p className="mb-0 mt-2 text-[15px] leading-relaxed text-muted">
          BLUFOR Planning is where a faction leader plans a side before the event. BLUFOR Tracking runs the game on the day. You sign in once:
          signing out of either signs you out of both.
        </p>
      </Card>
      <Card className="mt-4 p-6">
        <h2 className="m-0 text-[17px] font-semibold">Use BLUFOR Planning with an AI assistant</h2>
        <p className="mb-0 mt-2 text-[15px] leading-relaxed text-muted">
          BLUFOR Planning has an MCP server at <span className="break-all font-mono text-fg">https://blufor.hexception.com/plan/mcp</span>. Connect Claude,
          ChatGPT or another MCP client with your BLUFOR account (or an API token from Tracking’s Settings › API tokens). The assistant sees only the plans
          you can see. For now it can tell you who you are signed in as and list your plans; the setup tools come next, and anything that emails
          players, sends to Tracking or changes who has access will ask you to confirm first.
        </p>
      </Card>
    </main>
  )
}
