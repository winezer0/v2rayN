namespace v2rayN.WebAPI.Services;

public static class WebUiHosting
{
    public static void UseWebUi(this WebApplication app)
    {
        var fileProvider = app.Environment.WebRootFileProvider;
        if (!fileProvider.GetFileInfo("index.html").Exists)
        {
            return;
        }

        app.UseDefaultFiles(new DefaultFilesOptions
        {
            FileProvider = fileProvider,
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = fileProvider,
            OnPrepareResponse = context =>
            {
                if (context.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase)
                    || context.File.Name.Equals("webui-config.js", StringComparison.OrdinalIgnoreCase))
                {
                    context.Context.Response.Headers["Cache-Control"] = "no-store";
                }
            },
        });
    }
}
