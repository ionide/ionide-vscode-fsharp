namespace Ionide.VSCode.FSharp

open System
open Fable.Core
open Fable.Core.JsInterop
open Fable.Import.VSCode
open Fable.Import.VSCode.Vscode
open Ionide.VSCode.Helpers
open DTO

module node = Node.Api

module InfoPanel =

    let private isFsharpTextEditor (textEditor: TextEditor) =
        if JS.isDefined textEditor && JS.isDefined textEditor.document then
            let doc = textEditor.document

            match doc with
            | Document.FSharp
            | Document.FSharpScript -> true
            | _ -> false
        else
            false

    module Panel =

        let showdownOptions =
            Fable.Import.Showdown.showdown.getDefaultOptions () :?> Fable.Import.Showdown.Showdown.ConverterOptions

        showdownOptions.tables <- Some true

        let showdown = Fable.Import.Showdown.showdown.Converter.Create(showdownOptions)

        let mutable panel: WebviewPanel option = None

        let mutable locked = false

        let setContent str =
            panel
            |> Option.iter (fun p ->
                let str = showdown.makeHtml str

                let str =
                    sprintf
                        """
                    <html>
                    <head>
                    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline';">
                    <style>
                    pre {
                      color: var(--vscode-editor-foreground);
                      font-family: var(--vscode-editor-font-family);
                      font-weight: var(--vscode-editor-font-weight);
                      font-size: var(--vscode-editor-font-size);
                    }
                    code {
                      font-family: var(--vscode-editor-font-family);
                      font-weight: var(--vscode-editor-font-weight);
                      font-size: var(--vscode-editor-font-size);
                    }
                    </style>
                    </head>
                    <body>
                    %s
                    </body>
                    </html>
                    """
                        str

                p.webview.html <- str)

        let clear () =
            panel |> Option.iter (fun p -> p.webview.html <- "")

        let mapContent res =
            if isNotNull res then
                let res: DocumentationDescription = res.Data

                let fsharpBlock lines =
                    let cnt = (lines |> String.concat "\n")

                    if String.IsNullOrWhiteSpace cnt then
                        ""
                    else
                        sprintf "<pre>\n%s\n</pre>" cnt

                let sigContent =
                    res.Signature
                    |> String.split [| '\n' |]
                    |> Array.filter (not << String.IsNullOrWhiteSpace)
                    |> fsharpBlock

                let commentContent = res.Comment

                let footerContent = res.FooterLines |> String.concat "\n\n"

                let ctors =
                    res.Constructors
                    |> List.filter (not << String.IsNullOrWhiteSpace)
                    |> List.distinct
                    |> fsharpBlock

                let intfs =
                    res.Interfaces
                    |> List.filter (not << String.IsNullOrWhiteSpace)
                    |> List.distinct
                    |> List.sort
                    |> fsharpBlock

                let attrs =
                    res.Attributes
                    |> List.filter (not << String.IsNullOrWhiteSpace)
                    |> List.distinct
                    |> List.sort
                    |> fsharpBlock

                let fncs =
                    res.Functions
                    |> List.filter (not << String.IsNullOrWhiteSpace)
                    |> List.distinct
                    |> fsharpBlock

                let fields =
                    res.Fields
                    |> List.filter (not << String.IsNullOrWhiteSpace)
                    |> List.distinct
                    |> fsharpBlock

                let types =
                    res.DeclaredTypes
                    |> List.filter (not << String.IsNullOrWhiteSpace)
                    // Compiler-generated names start with '<' (e.g. <>c__DisplayClass, <MethodName>d__0)
                    // or contain '@' (F# closure types like MatchClosure@123).
                    // These are never useful to show in the Info Panel.
                    |> List.filter (fun t -> not (t.StartsWith("<") || t.Contains("@")))
                    |> List.distinct
                    |> fsharpBlock

                let res =
                    [| yield sigContent
                       if not (String.IsNullOrWhiteSpace commentContent) then
                           yield "---"
                           yield commentContent
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace types) then
                           yield "---"
                           yield "#### Declared Types"
                           yield types
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace attrs) then
                           yield "---"
                           yield "#### Attributes"
                           yield attrs
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace intfs) then
                           yield "---"
                           yield "#### Implemented Interfaces"
                           yield intfs
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace ctors) then
                           yield "---"
                           yield "#### Constructors"
                           yield ctors
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace fncs) then
                           yield "---"
                           yield "#### Functions"
                           yield fncs
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace fields) then
                           yield "---"
                           yield "#### Fields"
                           yield fields
                           yield "\n"
                       if not (String.IsNullOrWhiteSpace footerContent) then
                           yield "---"
                           yield (footerContent)

                       |]
                    |> String.concat "\n"

                Some res
            else
                None

        /// Counts the clicks on documentation links.
        /// A reply to a request from before the latest click is dropped, so the linked documentation stays visible.
        let mutable private linkClicks = 0

        /// True from a click on a documentation link until the next cursor or hover update.
        let mutable showsLink = false

        let update (textEditor: TextEditor) (selections: ResizeArray<Selection>) =
            promise {
                if isFsharpTextEditor textEditor && selections.Count > 0 && panel.IsSome then
                    let doc = textEditor.document
                    let pos = selections.[0].active
                    showsLink <- false
                    let clicks = linkClicks
                    let! res = LanguageService.documentation doc.uri (int pos.line) (int pos.character)

                    if clicks = linkClicks then
                        res |> Option.bind mapContent |> Option.iter setContent
                else
                    return ()
            }
            |> ignore

        let update' (textEditor: TextEditor) (pos: Position) =
            promise {
                if isFsharpTextEditor textEditor && panel.IsSome then
                    let doc = textEditor.document
                    showsLink <- false
                    let clicks = linkClicks
                    let! res = LanguageService.documentation doc.uri (int pos.line) (int pos.character)

                    if clicks = linkClicks then
                        res |> Option.bind mapContent |> Option.iter setContent
                else
                    return ()
            }
            |> ignore

        let updateOnLink request =
            promise {
                showsLink <- true
                linkClicks <- linkClicks + 1
                let clicks = linkClicks
                let! res = LanguageService.documentationForSymbol request

                if clicks = linkClicks then
                    res |> Option.bind mapContent |> Option.iter setContent
            }

    let mutable private timer = None

    let private clearTimer () =
        match timer with
        | Some t ->
            clearTimeout t
            timer <- None
        | _ -> ()

    /// <param name="showCursorSymbol">Fill a newly created panel with the documentation of the symbol at the cursor</param>
    let private revealPanel (showCursorSymbol: bool) =
        promise {
            match Panel.panel with
            | Some p -> p.reveal (!! -2, true)
            | None ->
                let opts =
                    createObj
                        [ "enableCommandUris" ==> true
                          "enableFindWidget" ==> true
                          "retainContextWhenHidden" ==> true ]

                let viewOpts = createObj [ "preserveFocus" ==> true; "viewColumn" ==> -2 ]

                let p = window.createWebviewPanel ("infoPanel", "Info Panel", !!viewOpts, opts)

                let onChange (event: WebviewPanelOnDidChangeViewStateEvent) =
                    Context.set "infoPanelFocused" event.webviewPanel.active

                let onClose () =
                    clearTimer ()
                    Panel.panel <- None

                p.onDidChangeViewState.Invoke(!!onChange) |> ignore

                p.onDidDispose.Invoke(!!onClose) |> ignore
                Panel.panel <- Some p

                if showCursorSymbol && not Panel.locked then
                    let textEditor = window.activeTextEditor.Value
                    Panel.update textEditor textEditor.selections
        }

    let private openPanel () = revealPanel true

    let private updatePanel () =
        match Panel.panel with
        | Some _ ->
            let textEditor = window.activeTextEditor.Value
            let selection = textEditor.selections
            Panel.update textEditor selection
        | None -> openPanel () |> ignore

    let private isOpenDocument (fileName: string) =
        let uri = (vscode.Uri.file fileName).toString ()
        workspace.textDocuments |> Seq.exists (fun doc -> doc.uri.toString () = uri)

    let private showDocumentation o =
        // If the panel doesn't exist, open it
        // This happens when using click on "Open documentation" from inside
        // the tooltip
        promise {
            // A pending cursor or hover update would replace the linked documentation
            clearTimer ()

            match Panel.panel with
            | Some _ -> ()
            | None -> do! revealPanel false

            // FSAC has no type check for a closed document.
            // Without a file name it uses the type check of its last documentation request.
            let fileName = !!o?FileName |> Option.filter isOpenDocument

            do!
                Panel.updateOnLink
                    { XmlSig = !!o?XmlDocSig
                      Assembly = !!o?AssemblyName
                      FileName = fileName
                      Line = !!o?Line
                      Character = !!o?Character }
        }

    let private selectionChanged (event: TextEditorSelectionChangeEvent) =
        let updateMode = "FSharp.infoPanelUpdate" |> Configuration.get "onCursorMove"

        if not Panel.locked && (updateMode = "onCursorMove" || updateMode = "both") then
            clearTimer ()
            timer <- Some(setTimeout (fun () -> Panel.update event.textEditor event.selections) 500.)


    let private documentParsedHandler (event: Notifications.DocumentParsedEvent) =
        if
            event.document = window.activeTextEditor.Value.document
            && not Panel.locked
            && not Panel.showsLink
        then
            clearTimer ()
            Panel.update window.activeTextEditor.Value window.activeTextEditor.Value.selections

        ()

    let tooltipRequested (pos: Position) =
        let updateMode = "FSharp.infoPanelUpdate" |> Configuration.get "onCursorMove"

        if updateMode = "onHover" || updateMode = "both" then
            clearTimer ()
            timer <- Some(setTimeout (fun () -> Panel.update' window.activeTextEditor.Value pos) 500.)


    let lockPanel () =
        Panel.locked <- true
        Context.set "infoPanelLocked" true
        ()

    let unlockPanel () =
        Panel.locked <- false
        Context.set "infoPanelLocked" false
        ()



    let activate (context: ExtensionContext) =
        let startLocked = "FSharp.infoPanelStartLocked" |> Configuration.get false

        let show = "FSharp.infoPanelShowOnStartup" |> Configuration.get false

        context.Subscribe(window.onDidChangeTextEditorSelection.Invoke(selectionChanged >> box >> Some))
        context.Subscribe(Notifications.onDocumentParsed.Invoke(documentParsedHandler >> box >> Some))
        context.Subscribe(Notifications.tooltipRequested.Invoke(tooltipRequested >> box >> Some))

        commands.registerCommand ("fsharp.openInfoPanel", openPanel |> objfy2)
        |> context.Subscribe

        commands.registerCommand ("fsharp.updateInfoPanel", updatePanel |> objfy2)
        |> context.Subscribe

        commands.registerCommand ("fsharp.openInfoPanel.lock", lockPanel |> objfy2)
        |> context.Subscribe

        commands.registerCommand ("fsharp.openInfoPanel.unlock", unlockPanel |> objfy2)
        |> context.Subscribe

        commands.registerCommand ("fsharp.showDocumentation", showDocumentation |> objfy2)
        |> context.Subscribe

        if startLocked then
            Panel.locked <- true

        if show && window.visibleTextEditors |> Seq.exists isFsharpTextEditor then
            openPanel () |> ignore
        else
            ()
