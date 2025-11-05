using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace CookingBot
{
    class Program
    {
        private static HttpClient httpClient = new HttpClient();
        private static Random random = new Random();
        private const string API_KEY = "982455de97ca4a1994c6eb8c04ee3feb";

        static async Task Main(string[] args)
        {
            var bot = new TelegramBotClient("8209632162:AAF4olHhKU8fDLvNw4I4Uoul22H-Gl8lnLI");

            var cts = new CancellationTokenSource();
            var options = new ReceiverOptions
            {
                AllowedUpdates = new[] { UpdateType.Message, UpdateType.CallbackQuery }
            };

            bot.StartReceiving(HandleUpdate, HandleError, options, cts.Token);

            Console.WriteLine("enter");
            Console.ReadLine();
            cts.Cancel();
        }

        static async Task HandleUpdate(ITelegramBotClient bot, Update update, CancellationToken token)
        {
            try
            {
                //текстовые сообщения
                if (update.Message?.Text != null)
                {
                    string text = update.Message.Text.Trim();
                    long chatId = update.Message.Chat.Id;

                    if (text == "/start" || string.IsNullOrEmpty(text))
                    {
                        await ShowMenu(bot, chatId, token);
                        return;
                    }

                    //ответ на запрос продуктов 
                    if (update.Message.ReplyToMessage != null)
                    {
                        await ProcessIngredients(bot, update.Message, token);
                        return;
                    }

                    await bot.SendMessage(chatId, "Не понял 😅 Давай начнем заново:", cancellationToken: token);
                    await ShowMenu(bot, chatId, token);
                }

                //нажатия на кнопки
                if (update.CallbackQuery != null)
                {
                    string data = update.CallbackQuery.Data;
                    long chatId = update.CallbackQuery.Message.Chat.Id;

                    if (data == "option1")
                    {
                        await bot.SendMessage(chatId,
                            "Отправь продукты через запятую (например: лук, яйца, сыр)",
                            replyMarkup: new ForceReplyMarkup(),
                            cancellationToken: token);
                    }
                    else if (data == "option2")
                    {
                        await bot.SendMessage(chatId,
                            "Отправь обязательные ингредиенты через запятую (например: лук, яйца, сыр)",
                            replyMarkup: new ForceReplyMarkup(),
                            cancellationToken: token);
                    }

                    await bot.AnswerCallbackQuery(update.CallbackQuery.Id, cancellationToken: token);
                }
            }
            catch
            {
                if (update.Message != null)
                    await ShowMenu(bot, update.Message.Chat.Id, token);
            }
        }

        static async Task ShowMenu(ITelegramBotClient bot, long chatId, CancellationToken token)
        {
            var keyboard = new InlineKeyboardMarkup(new[]
            {
                new[]
                {
                    InlineKeyboardButton.WithCallbackData("📋 Любые продукты", "option1"),
                    InlineKeyboardButton.WithCallbackData("✅ Все продукты", "option2")
                }
            });

            await bot.SendMessage(chatId,
                "Привет! 👋\n\nВыбери режим поиска:\n- Любые продукты - найду рецепт хотя бы с одним\n- Все продукты - найду рецепт со всеми указанными",
                replyMarkup: keyboard,
                cancellationToken: token);
        }

        static async Task ProcessIngredients(ITelegramBotClient bot, Message msg, CancellationToken token)
        {
            try
            {
                long chatId = msg.Chat.Id;
                var ingredients = msg.Text.Split(',').Select(x => x.Trim()).Where(x => !string.IsNullOrEmpty(x)).ToList();

                if (ingredients.Count == 0)
                {
                    await bot.SendMessage(chatId, "Не понял ингредиенты 😅 Попробуй еще раз!", cancellationToken: token);
                    await ShowMenu(bot, chatId, token);
                    return;
                }

                bool needAll = msg.ReplyToMessage.Text.Contains("обязательные");

                //перевод продуктов 
                string allIngredients = string.Join(", ", ingredients);
                string translatedAll = await Translate(allIngredients, "ru", "en");
                var translatedList = translatedAll.Split(',').Select(x => x.Trim()).ToList();

                //поиск
                string ingredientsParam = string.Join(",", translatedList);
                string url = $"https://api.spoonacular.com/recipes/findByIngredients?ingredients={ingredientsParam}&number=5&apiKey={API_KEY}";
                string response = await httpClient.GetStringAsync(url);
                JArray recipes = JArray.Parse(response);

                if (recipes.Count == 0)
                {
                    await bot.SendMessage(chatId, "Не нашел рецептов 😕 Попробуй другие продукты!", cancellationToken: token);
                    await ShowMenu(bot, chatId, token);
                    return;
                }

                
                var goodRecipes = new List<JObject>();
                foreach (JObject recipe in recipes)
                {
                    var usedIngs = recipe["usedIngredients"] as JArray;

                    if (needAll)
                    {
                        //все совпали
                        if (usedIngs.Count == translatedList.Count)
                        {
                            goodRecipes.Add(recipe);
                        }
                    }
                    else
                    {
                        //хотябы один
                        if (usedIngs.Count > 0)
                        {
                            goodRecipes.Add(recipe);
                        }
                    }
                }

                if (goodRecipes.Count == 0)
                {
                    await bot.SendMessage(chatId, "Не нашел рецептов 😕 Попробуй другие продукты!", cancellationToken: token);
                    await ShowMenu(bot, chatId, token);
                    return;
                }

                //рандом рецепт
                var chosenRecipe = goodRecipes[random.Next(goodRecipes.Count)];
                string recipeId = chosenRecipe["id"].ToString();

                //полная инфа
                string detailUrl = $"https://api.spoonacular.com/recipes/{recipeId}/information?apiKey={API_KEY}";
                string detailResponse = await httpClient.GetStringAsync(detailUrl);
                JObject fullRecipe = JObject.Parse(detailResponse);

                //название
                string title = await Translate(fullRecipe["title"].ToString(), "en", "ru");

                //описание
                string summary = RemoveHtml(fullRecipe["summary"]?.ToString() ?? "");
                if (summary.Length > 200) summary = summary.Substring(0, 200) + "...";

                //ингридиенты в строку, перевод всех сразу
                string allIngsText = "";
                var extIngs = fullRecipe["extendedIngredients"] as JArray;
                foreach (JObject ing in extIngs)
                {
                    string name = ing["name"].ToString();
                    string amount = ing["amount"]?.ToString() ?? "";
                    string unit = ing["unit"]?.ToString() ?? "";
                    allIngsText += $"{amount} {unit} {name}|";
                }

                string translatedIngs = await Translate(allIngsText, "en", "ru");
                var ingsList = translatedIngs.Split('|').Where(x => !string.IsNullOrEmpty(x)).ToList();

                string ingredientsText = "";
                foreach (var ing in ingsList)
                {
                    ingredientsText += $"- {ing}\n";
                }

                //инструкции
                string instructions = "";
                var steps = fullRecipe["analyzedInstructions"]?[0]?["steps"] as JArray;
                if (steps != null)
                {
                    var stepsList = new List<string>();
                    string batch = "";

                    //разбиваем по 400 символов
                    foreach (var step in steps)
                    {
                        string stepText = step["step"].ToString();

                        if (batch.Length + stepText.Length > 400)
                        {
                            //переводим
                            if (!string.IsNullOrEmpty(batch))
                            {
                                string translated = await Translate(batch, "en", "ru");
                                var parts = translated.Split('|').Where(x => !string.IsNullOrEmpty(x));
                                stepsList.AddRange(parts);
                                batch = "";
                            }
                        }

                        batch += stepText + "|";
                    }

                    //перевод остатка
                    if (!string.IsNullOrEmpty(batch))
                    {
                        string translated = await Translate(batch, "en", "ru");
                        var parts = translated.Split('|').Where(x => !string.IsNullOrEmpty(x));
                        stepsList.AddRange(parts);
                    }

                    for (int i = 0; i < stepsList.Count; i++)
                    {
                        instructions += $"{i + 1}. {stepsList[i]}\n";
                    }

                    //отправляем результат
                    string image = fullRecipe["image"]?.ToString();
                    if (!string.IsNullOrEmpty(image))
                    {
                        await bot.SendPhoto(chatId, image, cancellationToken: token);
                    }

                    string message = $"🍽️ *{title}*\n\n" +
                                    $"🛒 *Ингредиенты:*\n{ingredientsText}\n" +
                                    $"📋 *Инструкции:*\n{instructions}";

                    //разбиваем на сообщения
                    if (message.Length > 4000)
                    {
                        var parts = SplitMessage(message, 4000);
                        foreach (var part in parts)
                        {
                            await bot.SendMessage(chatId, part, parseMode: ParseMode.Markdown, cancellationToken: token);
                        }
                    }
                    else
                    {
                        await bot.SendMessage(chatId, message, parseMode: ParseMode.Markdown, cancellationToken: token);
                    }
                }

                await bot.SendMessage(chatId, "Хочешь еще рецепт? 😊", cancellationToken: token);
                await ShowMenu(bot, chatId, token);
            }
            catch
            {
                await bot.SendMessage(msg.Chat.Id, "Ошибка 😞 Попробуй позже!", cancellationToken: token);
                await ShowMenu(bot, msg.Chat.Id, token);
            }
        }

        static async Task<string> Translate(string text, string from, string to)
        {
            if (string.IsNullOrEmpty(text)) return text;

            try
            {
                string url = $"http://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={from}|{to}";
                string response = await httpClient.GetStringAsync(url);
                var json = JObject.Parse(response);
                return json["responseData"]["translatedText"].ToString();
            }
            catch
            {
                return text;
            }
        }

        static List<string> SplitMessage(string text, int maxLen)
        {
            var result = new List<string>();
            var lines = text.Split('\n');
            string current = "";

            foreach (var line in lines)
            {
                if (current.Length + line.Length > maxLen)
                {
                    result.Add(current);
                    current = line + "\n";
                }
                else
                {
                    current += line + "\n";
                }
            }

            if (!string.IsNullOrEmpty(current))
                result.Add(current);

            return result;
        }

        static string RemoveHtml(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return Regex.Replace(text, "<.*?>", "");
        }

        static Task HandleError(ITelegramBotClient bot, Exception ex, CancellationToken token)
        {
            Console.WriteLine($"Error: {ex.Message}");
            return Task.CompletedTask;
        }
    }
}