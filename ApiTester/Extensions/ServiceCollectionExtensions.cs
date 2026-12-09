using ApiTester.Services;
using ApiTester.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ApiTester.Extensions
{
    public static class ServiceCollectionExtensions
    {
        public static void AddCommonServices(this IServiceCollection collection)
        {
            collection.AddSingleton(_ => new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }));
            collection.AddSingleton<IPersistenceService, PersistenceService>();
            collection.AddSingleton<IFormatterService, FormatterService>();
            collection.AddTransient<MainWindowViewModel>();
            collection.AddTransient<HttpRequestResultViewModel>();
        }
    }
}