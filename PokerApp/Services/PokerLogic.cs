using Microsoft.AspNetCore.Authentication;

namespace PokerApp.Services;
public class PokerLogic
{
    public static List<(string suit, int value)> GenerateDeck()
    {
        string[] suits = ["Pi", "Ko", "Ka", "Tr"];
        List<(string, int)> deck = [];

        foreach (var suit in suits)
            for (int value = 2; value <= 14; value++)
                deck.Add((suit, value));

        return deck;
    }

    public void Shuffle(List<(string suit, int value)> deck)
    {   
        GenerateDeck();
        var rng = new Random();
        int n = deck.Count;
        while (n > 1)
        {
            n--;
            int k = rng.Next(n + 1);
            (deck[n], deck[k]) = (deck[k], deck[n]);
        }
    }

    public List<(string suit, int value)> DealHand(int numberOfCards, List<(string suit, int value)> deck)
    {
            var hand = deck.Take(0).ToList();
        if (deck.Count() >= 5)
        {   
            hand = deck.Take(numberOfCards).ToList();
            deck.RemoveRange(0, numberOfCards);
            return hand;
        } else
        {
            return hand;
        }
    }
    public List<(string suit, int value)> DealHandAdd(int numberOfCards, List<(string suit, int value)> deck, List<(string suit, int value)> hand)
    {
        if (deck.Count() >= 5)
        {   
            hand.Add(deck.Take(numberOfCards).ToList()[0]);
            deck.RemoveRange(0, numberOfCards);
            return hand;
        } else
        {
            return hand;
        }
    }
}