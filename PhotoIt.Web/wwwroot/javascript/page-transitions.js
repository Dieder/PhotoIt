window.pageTransitions = {
    play(element, effect, backwards) {
        if (!element) return;
        const effects = ["Curtain", "Circular", "InOut", "MultiDirectional", "Sliding", "BasicPage"];
        for (const name of effects) element.classList.remove(`transition-${name}`);
        element.classList.toggle("transition-reverse", backwards);
        // Restart the same animation on successive navigations without retaining timers.
        void element.offsetWidth;
        if (effects.includes(effect)) element.classList.add(`transition-${effect}`);
    }
};
